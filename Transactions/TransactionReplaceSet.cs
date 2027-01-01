using System.Data;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Dapper;

namespace Clayzor.Lib.Entities.Transactions;

public sealed partial class TransactionWriteCoordinator
{
    /// <summary>Атомарно заменяет проверенные исходные записи новым полным набором.</summary>
    public static async Task<TransactionSetWriteResult> ReplaceSetAsync(DbManager documents, DbManager users,
        DbManager people, string? windowsPrincipal, IReadOnlyList<FinancialTransaction> originals,
        IReadOnlyList<FinancialTransaction> rows,
        IReadOnlyCollection<TransactionWarningKind>? acknowledgedWarnings = null,
        IReadOnlyCollection<string>? acknowledgedDuplicates = null,
        IReadOnlyDictionary<int, DateTime>? sourceStamps = null, CancellationToken cancellationToken = default,
        bool preserveDocumentCalculation = false)
    {
        if (rows.Count == 0 || rows.Count > 100 ||
            originals.Select(x => x.Id).Distinct().Count() != originals.Count || originals.Any(x => x.Id <= 0))
            throw new FormatException("Некорректный состав замены.");
        if (originals.Any(x => x.ProofDocumentId is null))
            throw new FormatException("У исходной строки замены нет документа-подтверждения.");
        if (sourceStamps is { Count: > 0 } && originals.Concat(rows).Any(x =>
            x.ProofDocumentId is not int proof || !sourceStamps.ContainsKey(proof)))
            throw new FormatException("Состав замены выходит за заблокированную цепочку документов.");
        var current = await Employee.GetCurrentWithRolesAsync(users, windowsPrincipal, cancellationToken);
        if (current is null) throw new UnauthorizedAccessException("Не удалось определить сотрудника.");
        var access = await TransactionAccess.ReadAsync(documents, current, cancellationToken);
        if (!access.CanCreate || originals.Count > 0 && !access.CanDelete ||
            originals.Any(x => !access.CanWriteGroup(current, x.GroupId, x, x)))
            throw new UnauthorizedAccessException("Замена финансовых операций недоступна.");
        var prepared = new List<FinancialTransaction>();
        foreach (var row in rows)
        {
            if (row.Id != 0) throw new FormatException("Новая часть замены содержит существующий ID.");
            var target = row.Clone();
            var type = (await documents.QueryRequiredAsync<TransactionTypeInfo>(SQLQueries.SELECT_ТипФинансовойОперации,
                target, cancellationToken)).SingleOrDefault() ?? throw new FormatException("Тип операции недоступен.");
            if (!access.CanWriteGroup(current, type.GroupId, null, target))
                throw new UnauthorizedAccessException("Тип вне области роли.");
            target.GroupId = type.GroupId;
            NormalizeForSave(target, preserveDocumentCalculation);
            if (Validate(target) is { Count: > 0 } errors) throw new FormatException(string.Join("\n", errors));
            await ValidateChangedPersonsAsync(people, null, target, cancellationToken);
            await ValidateChangedDocumentsAsync(documents, null, target, cancellationToken);
            await ValidateChangedStoresAsync(people, null, target, cancellationToken, preserveDocumentCalculation);
            await ValidateChangedProjectsAsync(people, users, current, access, null, target, cancellationToken);
            prepared.Add(target);
        }
        var warnings = prepared.SelectMany(Warnings).ToHashSet();
        if (warnings.Count > 0 && !(acknowledgedWarnings ?? []).ToHashSet().SetEquals(warnings))
            throw new TransactionConfirmationRequiredException(warnings.ToArray());
        return await ReplaceSetCoreAsync(documents, current, access, originals, prepared, cancellationToken, sourceStamps,
            acknowledgedDuplicates, preserveDocumentCalculation,
            ct => Employee.GetCurrentWithRolesAsync(users, windowsPrincipal, ct));
    }

    internal static async Task<TransactionSetWriteResult> ReplaceSetCoreAsync(DbManager documents, Employee current,
        TransactionAccess access, IReadOnlyList<FinancialTransaction> originals, IReadOnlyList<FinancialTransaction> rows,
        CancellationToken cancellationToken, IReadOnlyDictionary<int, DateTime>? sourceStamps = null,
        IReadOnlyCollection<string>? acknowledgedDuplicates = null, bool preserveDocumentCalculation = false,
        Func<CancellationToken, Task<Employee?>>? refreshUser = null)
    {
        if (!access.CanCreate || originals.Count > 0 && !access.CanDelete)
            throw new UnauthorizedAccessException("Замена набора недоступна.");
        if (originals.Any(x => x.ProofDocumentId is null))
            throw new FormatException("У исходной строки замены нет документа-подтверждения.");
        if (sourceStamps is { Count: > 0 } && originals.Concat(rows).Any(x =>
            x.ProofDocumentId is not int proof || !sourceStamps.ContainsKey(proof)))
            throw new FormatException("Состав замены выходит за заблокированную цепочку документов.");
        return await documents.RunDbAsync<TransactionSetWriteResult>(SQLQueries.DELETE_ФинансоваяОперация, originals, async connection =>
        {
            await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            var ids = new List<int>();
            try
            {
                if (refreshUser is not null)
                {
                    var fresh = await refreshUser(cancellationToken) ??
                        throw new UnauthorizedAccessException("Не удалось подтвердить сотрудника перед заменой набора.");
                    if (fresh.Id != current.Id) throw new UnauthorizedAccessException("Изменился текущий сотрудник.");
                    current = fresh;
                }
                if (originals.Count > 0) await RequireGrantAsync(connection, transaction, false, cancellationToken, deleting: true);
                await RequireGrantAsync(connection, transaction, true, cancellationToken);
                var replacedIds = originals.Select(x => x.Id).ToHashSet();
                var duplicates = new Dictionary<int, IReadOnlyList<int>>();
                foreach (var documentId in rows.Select(x => x.ProofDocumentId).OfType<int>().Where(x => x > 0).Distinct().Order())
                {
                    var existing = (await TransactionCreationRules.DuplicatesAsync(connection, transaction, documentId, 0,
                        cancellationToken)).Where(x => !replacedIds.Contains(x)).ToArray();
                    if (existing.Length > 0) duplicates.Add(documentId, existing);
                }
                var tokens = duplicates.Select(x => TransactionDuplicateConfirmationRequiredException.CompositionToken(
                    x.Key, x.Value)).ToHashSet();
                if (tokens.Count > 0 && !(acknowledgedDuplicates ?? []).ToHashSet().SetEquals(tokens))
                    throw new TransactionDuplicateConfirmationRequiredException(duplicates);
                foreach (var stamp in sourceStamps ?? new Dictionary<int, DateTime>())
                {
                    var source = await connection.QuerySingleOrDefaultAsync<SourceVersion>(Command(
                        SQLQueries.SELECT_ВерсияИсточникаФинансовойОперации, new { Id = stamp.Key }, transaction, cancellationToken));
                    if (source is null || source.Id != stamp.Key || source.ChangedAt != stamp.Value)
                    {
                        await RollbackAsync(transaction);
                        return new() { Status = TransactionWriteStatus.Conflict };
                    }
                }
                if (originals.Count > 0)
                {
                    var actual = new List<FinancialTransaction>();
                    var proofIds = sourceStamps is { Count: > 0 }
                        ? sourceStamps.Keys
                        : originals.Select(x => x.ProofDocumentId!.Value).Distinct();
                    foreach (var proofId in proofIds.Order())
                        actual.AddRange(await connection.QueryAsync<FinancialTransaction>(Command(
                            SQLQueries.SELECT_СтрокиЗаменыФинансовыхОпераций, new { ProofId = proofId },
                            transaction, cancellationToken)));
                    if (actual.Select(x => x.Id).ToHashSet().SetEquals(originals.Select(x => x.Id)) == false)
                    {
                        await RollbackAsync(transaction);
                        return new() { Status = TransactionWriteStatus.Conflict };
                    }
                }
                foreach (var original in originals)
                {
                    var currentRow = await ReadAsync(connection, transaction, current.Id, original.Id, true, cancellationToken);
                    if (currentRow is null)
                    {
                        await RollbackAsync(transaction);
                        return new() { Status = TransactionWriteStatus.NotFound };
                    }
                    if (!SameSnapshot(currentRow, original))
                    {
                        await RollbackAsync(transaction);
                        return new() { Status = TransactionWriteStatus.Conflict };
                    }
                    if (!access.CanWriteGroup(current, currentRow.GroupId, original, currentRow))
                        throw new UnauthorizedAccessException("Исходный тип вне области роли.");
                    var count = await connection.ExecuteScalarAsync<int>(Command(SQLQueries.DELETE_ФинансоваяОперация,
                        new { original.Id }, transaction, cancellationToken));
                    if (count != 1 || await ReadAsync(connection, transaction, current.Id, original.Id, false, cancellationToken) is not null)
                        throw new InvalidOperationException("Не подтверждено удаление исходной строки.");
                }
                foreach (var value in rows)
                {
                    var target = value.Clone();
                    target.ChangedBy = current.Id;
                    target.ChangedAt = null;
                    var type = await connection.QuerySingleOrDefaultAsync<TransactionTypeInfo>(Command(
                        SQLQueries.SELECT_ТипФинансовойОперации, target, transaction, cancellationToken));
                    if (type is null || !access.CanWriteGroup(current, type.GroupId, null, target))
                        throw new UnauthorizedAccessException("Новый тип вне области роли.");
                    target.GroupId = type.GroupId;
                    NormalizeForSave(target, preserveDocumentCalculation);
                    var id = await connection.ExecuteScalarAsync<int>(Command(SQLQueries.INSERT_ФинансоваяОперация,
                        WriteParameters(target, null), transaction, cancellationToken));
                    if (id <= 0) throw new InvalidOperationException("Не получен код новой строки.");
                    ids.Add(id);
                    var row = await ReadAsync(connection, transaction, current.Id, id, false, cancellationToken) ??
                        throw new InvalidOperationException("Новая строка не найдена до commit.");
                    if (!SameBusiness(row, target) || row.ChangedBy != current.Id || !row.ChangedAt.HasValue)
                        throw new InvalidOperationException("Новая строка не совпала с подтверждённым вводом.");
                }
            }
            catch
            {
                await RollbackAsync(transaction);
                throw;
            }
            try { await transaction.CommitAsync(CancellationToken.None); }
            catch (Exception error) { throw new TransactionCommitUnknownException(ids, true, error); }
            try
            {
                var result = new List<FinancialTransaction>();
                foreach (var id in ids)
                    result.Add(await ReadAsync(connection, null, current.Id, id, false, cancellationToken) ??
                        throw new InvalidOperationException("Не удалось перечитать новую строку."));
                return new() { Status = TransactionWriteStatus.Saved, Ids = ids, Rows = result };
            }
            catch (Exception)
            {
                return new() { Status = TransactionWriteStatus.ReadFailed, Ids = ids };
            }
        });
    }

    private sealed class SourceVersion
    {
        public int Id { get; set; }
        public DateTime ChangedAt { get; set; }
    }
}
