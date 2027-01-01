using System.Data;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Dapper;

namespace Clayzor.Lib.Entities.Transactions;

/// <summary>Требуется явное согласие на операции с уже использованными документами.</summary>
public sealed class TransactionDuplicateConfirmationRequiredException : Exception
{
    /// <summary>Сохраняет актуальный набор документов.</summary>
    public TransactionDuplicateConfirmationRequiredException(IReadOnlyDictionary<int, IReadOnlyList<int>> duplicates)
        : base("Подтвердите создание дополнительных операций по уже использованным документам.")
    {
        Rows = duplicates.ToDictionary(x => x.Key, x => (IReadOnlyList<int>)x.Value.Order().ToArray());
        DocumentIds = Rows.Keys.Order().ToArray();
        RowTokens = Rows.Select(x => CompositionToken(x.Key, x.Value)).ToArray();
    }

    /// <summary>Документы с существующими операциями.</summary>
    public IReadOnlyCollection<int> DocumentIds { get; }

    /// <summary>Точный состав существующих операций по каждому документу.</summary>
    public IReadOnlyDictionary<int, IReadOnlyList<int>> Rows { get; }

    /// <summary>Неизменяемые признаки состава, подтверждённые пользователем.</summary>
    public IReadOnlyCollection<string> RowTokens { get; }

    /// <summary>Формирует признак согласия на конкретный набор существующих операций документа.</summary>
    public static string CompositionToken(int documentId, IEnumerable<int> transactionIds) =>
        documentId.ToString() + ":" + string.Join(',', transactionIds.Order());
}

/// <summary>Результат атомарного создания набора.</summary>
public sealed record TransactionSetWriteResult
{
    /// <summary>Статус всей операции.</summary>
    public TransactionWriteStatus Status { get; init; }
    /// <summary>Полученные коды в порядке набора.</summary>
    public IReadOnlyList<int> Ids { get; init; } = [];
    /// <summary>Прочитанные строки после commit.</summary>
    public IReadOnlyList<FinancialTransaction> Rows { get; init; } = [];
    /// <summary>Commit подтверждён, включая отказ последующего чтения.</summary>
    public bool Committed => Status is TransactionWriteStatus.Saved or TransactionWriteStatus.ReadFailed;
}

public sealed partial class TransactionWriteCoordinator
{
    /// <summary>Создаёт полный новый набор одной транзакцией после свежих проверок.</summary>
    public static async Task<TransactionSetWriteResult> CreateSetAsync(DbManager documents, DbManager users,
        DbManager people, string? windowsPrincipal, IReadOnlyList<FinancialTransaction> rows,
        IReadOnlyCollection<TransactionWarningKind>? acknowledgedWarnings = null,
        IReadOnlyCollection<string>? acknowledgedDuplicates = null, CancellationToken cancellationToken = default,
        bool preserveDocumentCalculation = false)
    {
        if (rows.Count == 0 || rows.Count > 100) throw new FormatException("Пустой или чрезмерный набор операций.");
        var current = await Employee.GetCurrentWithRolesAsync(users, windowsPrincipal, cancellationToken);
        if (current is null) throw new UnauthorizedAccessException("Не удалось определить сотрудника.");
        var access = await TransactionAccess.ReadAsync(documents, current, cancellationToken);
        if (!access.CanCreate) throw new UnauthorizedAccessException("Создание финансовых операций недоступно.");
        var prepared = new List<FinancialTransaction>();
        foreach (var row in rows)
        {
            if (row.Id != 0) throw new FormatException("Атомарный набор принимает только новые записи.");
            var target = row.Clone();
            var type = (await documents.QueryRequiredAsync<TransactionTypeInfo>(SQLQueries.SELECT_ТипФинансовойОперации,
                target, cancellationToken)).SingleOrDefault() ?? throw new FormatException("Тип операции недоступен.");
            if (!access.CanWriteGroup(current, type.GroupId, null, target))
                throw new UnauthorizedAccessException("Тип вне области текущей роли.");
            target.GroupId = type.GroupId;
            NormalizeForSave(target, preserveDocumentCalculation);
            if (Validate(target) is { Count: > 0 } errors)
                throw new FormatException($"Строка {prepared.Count + 1}: {string.Join("\n", errors)}");
            await ValidateChangedPersonsAsync(people, null, target, cancellationToken);
            await ValidateChangedDocumentsAsync(documents, null, target, cancellationToken);
            await ValidateChangedStoresAsync(people, null, target, cancellationToken, preserveDocumentCalculation);
            await ValidateChangedProjectsAsync(people, users, current, access, null, target, cancellationToken);
            prepared.Add(target);
        }
        var warnings = prepared.SelectMany(Warnings).ToHashSet();
        if (warnings.Count > 0 && !(acknowledgedWarnings ?? []).ToHashSet().SetEquals(warnings))
            throw new TransactionConfirmationRequiredException(warnings.ToArray());
        return await CreateSetCoreAsync(documents, current, access, prepared, cancellationToken, acknowledgedDuplicates,
            preserveDocumentCalculation, ct => Employee.GetCurrentWithRolesAsync(users, windowsPrincipal, ct));
    }

    internal static async Task<TransactionSetWriteResult> CreateSetCoreAsync(DbManager documents, Employee current,
        TransactionAccess access, IReadOnlyList<FinancialTransaction> rows, CancellationToken cancellationToken,
        IReadOnlyCollection<string>? acknowledgedDuplicates = null, bool preserveDocumentCalculation = false,
        Func<CancellationToken, Task<Employee?>>? refreshUser = null)
    {
        if (!access.CanCreate || rows.Count == 0) throw new UnauthorizedAccessException("Создание набора недоступно.");
        return await documents.RunDbAsync<TransactionSetWriteResult>(SQLQueries.INSERT_ФинансоваяОперация, rows, async connection =>
        {
            await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            var ids = new List<int>();
            try
            {
                if (refreshUser is not null)
                {
                    var fresh = await refreshUser(cancellationToken) ??
                        throw new UnauthorizedAccessException("Не удалось подтвердить сотрудника перед записью набора.");
                    if (fresh.Id != current.Id) throw new UnauthorizedAccessException("Изменился текущий сотрудник.");
                    current = fresh;
                }
                await RequireGrantAsync(connection, transaction, true, cancellationToken);
                var duplicates = new Dictionary<int, IReadOnlyList<int>>();
                foreach (var documentId in rows.Select(x => x.ProofDocumentId).OfType<int>().Where(x => x > 0).Distinct().Order())
                {
                    var existing = await TransactionCreationRules.DuplicatesAsync(connection, transaction, documentId, 0,
                        cancellationToken);
                    if (existing.Count > 0) duplicates.Add(documentId, existing);
                }
                var tokens = duplicates.Select(x => TransactionDuplicateConfirmationRequiredException.CompositionToken(
                    x.Key, x.Value)).ToHashSet();
                if (tokens.Count > 0 && !(acknowledgedDuplicates ?? []).ToHashSet().SetEquals(tokens))
                    throw new TransactionDuplicateConfirmationRequiredException(duplicates);
                foreach (var value in rows)
                {
                    var target = value.Clone();
                    target.ChangedBy = current.Id;
                    target.ChangedAt = null;
                    var type = await connection.QuerySingleOrDefaultAsync<TransactionTypeInfo>(Command(
                        SQLQueries.SELECT_ТипФинансовойОперации, target, transaction, cancellationToken));
                    if (type is null || !access.CanWriteGroup(current, type.GroupId, null, target))
                        throw new UnauthorizedAccessException("Тип записи вне области роли.");
                    target.GroupId = type.GroupId;
                    NormalizeForSave(target, preserveDocumentCalculation);
                    var id = await connection.ExecuteScalarAsync<int>(Command(SQLQueries.INSERT_ФинансоваяОперация,
                        WriteParameters(target, null), transaction, cancellationToken));
                    if (id <= 0) throw new InvalidOperationException("Не получен код строки набора.");
                    ids.Add(id);
                    var row = await ReadAsync(connection, transaction, current.Id,id, false, cancellationToken) ??
                        throw new InvalidOperationException("Строка набора не найдена до commit.");
                    if (!SameBusiness(row, target) || row.ChangedBy != current.Id || !row.ChangedAt.HasValue)
                        throw new InvalidOperationException("Строка набора не совпала с подтверждённым вводом.");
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
                    result.Add(await ReadAsync(connection, null, current.Id,id, false, cancellationToken) ??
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
