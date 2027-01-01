using System.Data;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Dapper;

namespace Clayzor.Lib.Entities.Transactions;

public sealed partial class TransactionWriteCoordinator
{
    /// <summary>Атомарно обновляет основную строку по исходной версии и добавляет зависимые новые строки.</summary>
    public static async Task<TransactionSetWriteResult> UpdateSetAsync(DbManager documents, DbManager users,
        DbManager people, string? windowsPrincipal, FinancialTransaction original, IReadOnlyList<FinancialTransaction> rows,
        int primaryIndex, IReadOnlyCollection<TransactionWarningKind>? acknowledgedWarnings = null,
        IReadOnlyCollection<string>? acknowledgedDuplicates = null, CancellationToken cancellationToken = default,
        bool preserveDocumentCalculation = false)
    {
        if (original.Id <= 0 || rows.Count == 0 || rows.Count > 100 || primaryIndex < 0 || primaryIndex >= rows.Count)
            throw new FormatException("Некорректный состав изменяемого набора.");
        var current = await Employee.GetCurrentWithRolesAsync(users, windowsPrincipal, cancellationToken) ??
            throw new UnauthorizedAccessException("Не удалось определить сотрудника.");
        var access = await TransactionAccess.ReadAsync(documents, current, cancellationToken);
        if (!access.CanEdit || rows.Count > 1 && !access.CanCreate)
            throw new UnauthorizedAccessException("Изменение набора финансовых операций недоступно.");
        var prepared = new List<FinancialTransaction>();
        for (var index = 0; index < rows.Count; index++)
        {
            var target = rows[index].Clone();
            if (index == primaryIndex)
            {
                if (target.Id != 0 && target.Id != original.Id)
                    throw new FormatException("Основная строка относится к другой операции.");
                target.Id = original.Id;
            }
            else if (target.Id != 0) throw new FormatException("Дополнительная строка набора уже существует.");
            var type = (await documents.QueryRequiredAsync<TransactionTypeInfo>(SQLQueries.SELECT_ТипФинансовойОперации,
                target, cancellationToken)).SingleOrDefault() ?? throw new FormatException("Тип операции недоступен.");
            if (!access.CanWriteGroup(current, type.GroupId, index == primaryIndex ? original : null, target))
                throw new UnauthorizedAccessException("Тип операции вне области текущей роли.");
            target.GroupId = type.GroupId;
            NormalizeForSave(target, preserveDocumentCalculation);
            if (Validate(target) is { Count: > 0 } errors)
                throw new FormatException($"Строка {index + 1}: {string.Join("\n", errors)}");
            await ValidateChangedPersonsAsync(people, index == primaryIndex ? original : null, target, cancellationToken);
            await ValidateChangedDocumentsAsync(documents, index == primaryIndex ? original : null, target, cancellationToken);
            await ValidateChangedStoresAsync(people, index == primaryIndex ? original : null, target, cancellationToken,
                preserveDocumentCalculation);
            await ValidateChangedProjectsAsync(people, users, current, access,
                index == primaryIndex ? original : null, target, cancellationToken);
            prepared.Add(target);
        }
        var warnings = prepared.SelectMany(Warnings).ToHashSet();
        if (warnings.Count > 0 && !(acknowledgedWarnings ?? []).ToHashSet().SetEquals(warnings))
            throw new TransactionConfirmationRequiredException(warnings.ToArray());
        return await UpdateSetCoreAsync(documents, current, access, original, prepared, primaryIndex,
            acknowledgedDuplicates, cancellationToken, preserveDocumentCalculation,
            ct => Employee.GetCurrentWithRolesAsync(users, windowsPrincipal, ct));
    }

    internal static async Task<TransactionSetWriteResult> UpdateSetCoreAsync(DbManager documents, Employee current,
        TransactionAccess access, FinancialTransaction original, IReadOnlyList<FinancialTransaction> rows,
        int primaryIndex, IReadOnlyCollection<string>? acknowledgedDuplicates, CancellationToken cancellationToken,
        bool preserveDocumentCalculation = false, Func<CancellationToken, Task<Employee?>>? refreshUser = null)
    {
        if (!access.CanEdit || original.Id <= 0 || rows.Count == 0 || primaryIndex < 0 || primaryIndex >= rows.Count ||
            rows.Count > 1 && !access.CanCreate)
            throw new UnauthorizedAccessException("Изменение набора финансовых операций недоступно.");
        return await documents.RunDbAsync<TransactionSetWriteResult>(SQLQueries.SELECT_ФинансоваяОперацияДляЗаписи,
            original, async connection =>
        {
            await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            var ids = rows.Select((x, index) => index == primaryIndex ? original.Id : 0).ToList();
            try
            {
                if (refreshUser is not null)
                {
                    var fresh = await refreshUser(cancellationToken) ??
                        throw new UnauthorizedAccessException("Не удалось подтвердить сотрудника перед изменением набора.");
                    if (fresh.Id != current.Id) throw new UnauthorizedAccessException("Изменился текущий сотрудник.");
                    current = fresh;
                }
                await RequireGrantAsync(connection, transaction, false, cancellationToken);
                if (rows.Count > 1) await RequireGrantAsync(connection, transaction, true, cancellationToken);
                var currentRow = await ReadAsync(connection, transaction, current.Id, original.Id, true, cancellationToken);
                if (currentRow is null)
                {
                    await RollbackAsync(transaction);
                    return new() { Status = TransactionWriteStatus.NotFound, Ids = [original.Id] };
                }
                if (!SameSnapshot(currentRow, original) ||
                    !access.CanWriteGroup(current, currentRow.GroupId, original, currentRow))
                {
                    await RollbackAsync(transaction);
                    return new() { Status = TransactionWriteStatus.Conflict, Ids = [original.Id] };
                }
                var duplicates = new Dictionary<int, IReadOnlyList<int>>();
                foreach (var documentId in rows.Select(x => x.ProofDocumentId).OfType<int>().Where(x => x > 0).Distinct().Order())
                {
                    var existing = (await TransactionCreationRules.DuplicatesAsync(connection, transaction, documentId,
                        original.Id, cancellationToken)).ToArray();
                    if (existing.Length > 0) duplicates.Add(documentId, existing);
                }
                var tokens = duplicates.Select(x => TransactionDuplicateConfirmationRequiredException.CompositionToken(
                    x.Key, x.Value)).ToHashSet();
                if (tokens.Count > 0 && !(acknowledgedDuplicates ?? []).ToHashSet().SetEquals(tokens))
                    throw new TransactionDuplicateConfirmationRequiredException(duplicates);
                for (var index = 0; index < rows.Count; index++)
                {
                    var target = rows[index].Clone();
                    target.ChangedBy = current.Id;
                    target.ChangedAt = null;
                    var type = await connection.QuerySingleOrDefaultAsync<TransactionTypeInfo>(Command(
                        SQLQueries.SELECT_ТипФинансовойОперации, target, transaction, cancellationToken));
                    if (type is null || !access.CanWriteGroup(current, type.GroupId,
                        index == primaryIndex ? original : null, target))
                        throw new UnauthorizedAccessException("Тип записи вне области текущей роли.");
                    target.GroupId = type.GroupId;
                    NormalizeForSave(target, preserveDocumentCalculation);
                    if (index == primaryIndex)
                    {
                        target.Id = original.Id;
                        var changed = BusinessFields.Where(field => !Equals(field.Read(original), field.Read(target)))
                            .Select(field => field.Name).ToArray();
                        if (changed.Length > 0)
                        {
                            var count = await connection.ExecuteScalarAsync<int>(Command(
                                SQLQueries.UpdateFinancialOperation(changed), WriteParameters(target, original.ChangedAt),
                                transaction, cancellationToken));
                            if (count != 1) throw new InvalidOperationException("Не подтверждено изменение основной строки.");
                        }
                    }
                    else
                    {
                        target.Id = 0;
                        ids[index] = await connection.ExecuteScalarAsync<int>(Command(SQLQueries.INSERT_ФинансоваяОперация,
                            WriteParameters(target, null), transaction, cancellationToken));
                        if (ids[index] <= 0) throw new InvalidOperationException("Не получен код дополнительной строки.");
                    }
                    var stored = await ReadAsync(connection, transaction, current.Id, ids[index], false, cancellationToken) ??
                        throw new InvalidOperationException("Строка набора не найдена до commit.");
                    var changedByRequired = index != primaryIndex || BusinessChanged(original, target);
                    if (!SameBusiness(stored, target) ||
                        changedByRequired && (!stored.ChangedAt.HasValue || stored.ChangedBy != current.Id))
                        throw new InvalidOperationException("Строка набора не совпала с подтверждённым вводом.");
                }
            }
            catch
            {
                await RollbackAsync(transaction);
                throw;
            }
            try { await transaction.CommitAsync(CancellationToken.None); }
            catch (Exception error) { throw new TransactionCommitUnknownException(ids, false, error); }
            try
            {
                var result = new List<FinancialTransaction>();
                foreach (var id in ids)
                    result.Add(await ReadAsync(connection, null, current.Id, id, false, cancellationToken) ??
                        throw new InvalidOperationException("Не удалось перечитать строку набора."));
                return new() { Status = TransactionWriteStatus.Saved, Ids = ids, Rows = result };
            }
            catch (Exception)
            {
                return new() { Status = TransactionWriteStatus.ReadFailed, Ids = ids };
            }
        });
    }
}
