using System.Data;
using System.Data.Common;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.BProjects;
using Clayzor.Lib.Entities.Inventory;
using Dapper;

namespace Clayzor.Lib.Entities.Transactions;

/// <summary>Исход записи финансовой операции.</summary>
public enum TransactionWriteStatus
{
    /// <summary>Запись подтверждена.</summary>
    Saved,
    /// <summary>Удаление подтверждено.</summary>
    Deleted,
    /// <summary>Запись сохранена, но повторное чтение не удалось.</summary>
    ReadFailed,
    /// <summary>Исходная версия изменилась.</summary>
    Conflict,
    /// <summary>Запись отсутствует или уже удалена.</summary>
    NotFound,
    /// <summary>Исход неизвестен; повтор запрещён.</summary>
    Unknown
}

/// <summary>Независимое предупреждение перед ручной записью.</summary>
public enum TransactionWarningKind
{
    /// <summary>Не выбрано основание.</summary>
    Basis,
    /// <summary>Не выбрано подтверждение.</summary>
    Proof,
    /// <summary>Не выбран договор.</summary>
    Contract,
    /// <summary>Не выбран склад ДО.</summary>
    StoreBefore,
    /// <summary>Не выбран склад ПОСЛЕ.</summary>
    StoreAfter
}

/// <summary>Для записи требуется подтверждение всего актуального набора предупреждений.</summary>
public sealed class TransactionConfirmationRequiredException : Exception
{
    /// <summary>Создаёт отказ с неизменяемым набором предупреждений.</summary>
    public TransactionConfirmationRequiredException(IReadOnlyCollection<TransactionWarningKind> warnings)
        : base("Подтвердите запись с незаполненными необязательными связями.") => Warnings = warnings.ToArray();

    /// <summary>Предупреждения, которые необходимо подтвердить одновременно.</summary>
    public IReadOnlyCollection<TransactionWarningKind> Warnings { get; }
}

/// <summary>Результат commit или отката неизвестен; финансовую команду нельзя повторять вслепую.</summary>
public sealed class TransactionCommitUnknownException : Exception
{
    /// <summary>Сохраняет контекст для последующей сверки без повторной команды.</summary>
    public TransactionCommitUnknownException(int id, bool creating, Exception inner)
        : this(id > 0 ? [id] : [], creating, inner) { }

    /// <summary>Сохраняет все полученные коды составной операции.</summary>
    public TransactionCommitUnknownException(IReadOnlyList<int> ids, bool creating, Exception inner)
        : base("Не подтверждён результат финансовой операции. Перед повтором сверьте запись.", inner)
    {
        Ids = ids.ToArray();
        Id = Ids.FirstOrDefault();
        Creating = creating;
    }

    /// <summary>Все полученные до commit коды в порядке записи.</summary>
    public IReadOnlyList<int> Ids { get; }
    /// <summary>Полученный до commit код записи; 0 означает, что код ещё не получен.</summary>
    public int Id { get; }
    /// <summary>Неизвестный исход относится к созданию.</summary>
    public bool Creating { get; }
}

/// <summary>Результат одной финансовой команды.</summary>
public sealed record TransactionWriteResult
{
    /// <summary>Статус.</summary>
    public TransactionWriteStatus Status { get; init; }
    /// <summary>Постоянный код записи.</summary>
    public int Id { get; init; }
    /// <summary>Прочитанная после commit запись.</summary>
    public FinancialTransaction? Transaction { get; init; }
    /// <summary>Был ли подтверждён commit.</summary>
    public bool Committed => Status is TransactionWriteStatus.Saved or TransactionWriteStatus.ReadFailed or TransactionWriteStatus.Deleted;
}

/// <summary>Единая транзакция ручной записи и удаления финансовой операции.</summary>
public sealed partial class TransactionWriteCoordinator
{
    private static readonly (string Name, Func<FinancialTransaction, object?> Read)[] BusinessFields =
    [
        Field(nameof(FinancialTransaction.TypeId), x => x.TypeId),
        Field(nameof(FinancialTransaction.Date), x => x.Date),
        Field(nameof(FinancialTransaction.BasisDocumentId), x => x.BasisDocumentId),
        Field(nameof(FinancialTransaction.ProofDocumentId), x => x.ProofDocumentId),
        Field(nameof(FinancialTransaction.ContractDocumentId), x => x.ContractDocumentId),
        Field(nameof(FinancialTransaction.AnnexDocumentId), x => x.AnnexDocumentId),
        Field(nameof(FinancialTransaction.PersonBeforeId), x => x.PersonBeforeId),
        Field(nameof(FinancialTransaction.PersonAfterId), x => x.PersonAfterId),
        Field(nameof(FinancialTransaction.StoreBeforeId), x => x.StoreBeforeId),
        Field(nameof(FinancialTransaction.StoreAfterId), x => x.StoreAfterId),
        Field(nameof(FinancialTransaction.ProjectBeforeId), x => x.ProjectBeforeId),
        Field(nameof(FinancialTransaction.ProjectAfterId), x => x.ProjectAfterId),
        Field(nameof(FinancialTransaction.AmountRub), x => x.AmountRub),
        Field(nameof(FinancialTransaction.CurrencyId), x => x.CurrencyId),
        Field(nameof(FinancialTransaction.Amount), x => x.Amount),
        Field(nameof(FinancialTransaction.ResourceId), x => x.ResourceId),
        Field(nameof(FinancialTransaction.Quantity), x => x.Quantity),
        Field(nameof(FinancialTransaction.Description), x => x.Description)
    ];

    /// <summary>Сохраняет новую или существующую запись с актуальными правами и версией.</summary>
    public static async Task<TransactionWriteResult> SaveAsync(DbManager documents, DbManager users, DbManager people,
        string? windowsPrincipal, FinancialTransaction? original, FinancialTransaction target,
        IReadOnlyCollection<TransactionWarningKind>? acknowledgedWarnings = null,
        CancellationToken cancellationToken = default, IReadOnlyCollection<string>? acknowledgedDuplicates = null,
        bool preserveDocumentCalculation = false)
    {
        var current = await Employee.GetCurrentWithRolesAsync(users, windowsPrincipal, cancellationToken);
        if (current is null) throw new UnauthorizedAccessException("Не удалось определить сотрудника.");
        var access = await TransactionAccess.ReadAsync(documents, current, cancellationToken);
        if (original is null && !access.CanCreate || original is not null && !access.CanEdit)
            throw new UnauthorizedAccessException("Изменение финансовой операции недоступно.");
        target = target.Clone();
        var type = (await documents.QueryRequiredAsync<TransactionTypeInfo>(SQLQueries.SELECT_ТипФинансовойОперации,
            target, cancellationToken)).SingleOrDefault() ?? throw new FormatException("Выбранный тип операции недоступен.");
        if (!access.CanWriteGroup(current, type.GroupId, original, target))
            throw new UnauthorizedAccessException("Тип вне области текущей роли.");
        target.GroupId = type.GroupId;
        NormalizeForSave(target, preserveDocumentCalculation, original);
        await ValidateChangedPersonsAsync(people, original, target, cancellationToken);
        await ValidateChangedDocumentsAsync(documents, original, target, cancellationToken);
        await ValidateChangedStoresAsync(people, original, target, cancellationToken, preserveDocumentCalculation);
        await ValidateChangedProjectsAsync(people, users, current, access, original, target, cancellationToken);
        return await SaveCoreAsync(documents, current, access, original, target, acknowledgedWarnings, cancellationToken,
            acknowledgedDuplicates, preserveDocumentCalculation,
            ct => Employee.GetCurrentWithRolesAsync(users, windowsPrincipal, ct));
    }

    /// <summary>Удаляет только существующую запись с совпадающей исходной версией.</summary>
    public static async Task<TransactionWriteResult> DeleteAsync(DbManager documents, DbManager users,
        string? windowsPrincipal, FinancialTransaction original, CancellationToken cancellationToken = default)
    {
        if (original.Id <= 0) throw new FormatException("Новая запись не может быть удалена.");
        var current = await Employee.GetCurrentWithRolesAsync(users, windowsPrincipal, cancellationToken);
        if (current is null) throw new UnauthorizedAccessException("Не удалось определить сотрудника.");
        var access = await TransactionAccess.ReadAsync(documents, current, cancellationToken);
        return await DeleteCoreAsync(documents, current, access, original, cancellationToken,
            ct => Employee.GetCurrentWithRolesAsync(users, windowsPrincipal, ct));
    }

    /// <summary>Сравнивает все сохраняемые пользовательские поля без служебной версии.</summary>
    public static bool BusinessChanged(FinancialTransaction original, FinancialTransaction current) =>
        BusinessFields.Any(field => !Equals(field.Read(original), field.Read(current)));

    /// <summary>Применяет только подтверждённые правила ручной записи.</summary>
    public static void NormalizeForSave(FinancialTransaction target, bool preserveDocumentCalculation = false,
        FinancialTransaction? original = null)
    {
        target.Description ??= "";
        if (!preserveDocumentCalculation && target.TypeId is 1 or 61 or 62 or 63)
        {
            if (original is not null && original.TypeId == target.TypeId && original.Amount == target.Amount &&
                original.CurrencyId == target.CurrencyId && (preserveDocumentCalculation ||
                original.ResourceId == target.ResourceId && original.Quantity == target.Quantity))
            {
                target.ResourceId = original.ResourceId;
                target.Quantity = original.Quantity;
            }
            else
            {
                target.ResourceId = target.CurrencyId;
                target.Quantity = target.Amount;
            }
        }
        if (target.CurrencyId == (int)Валюты.Рубль) target.AmountRub = target.Amount;
    }

    /// <summary>Возвращает одновременно все блокирующие ошибки; ноль является заполненным числом.</summary>
    public static IReadOnlyList<string> Validate(FinancialTransaction target)
    {
        var errors = new List<string>();
        if (target.TypeId is null) errors.Add("Выберите тип операции.");
        else if (target.TypeId < 0) errors.Add("Заголовок группы нельзя сохранить как тип операции.");
        if (!target.Date.HasValue) errors.Add("Укажите дату операции.");
        if (!target.Amount.HasValue) errors.Add("Укажите сумму.");
        if (!target.CurrencyId.HasValue) errors.Add("Укажите валюту.");
        if (!target.AmountRub.HasValue) errors.Add("Укажите рублёвую сумму.");
        if (!target.ResourceId.HasValue) errors.Add("Укажите ресурс.");
        if (!target.Quantity.HasValue) errors.Add("Укажите количество.");
        if (target.Amount is decimal amount && !MoneyScale(amount)) errors.Add("Сумма поддерживает не более 4 знаков после запятой.");
        if (target.AmountRub is decimal rub && !MoneyScale(rub)) errors.Add("Рублёвая сумма поддерживает не более 4 знаков после запятой.");
        if (target.Quantity is decimal quantity && !MoneyScale(quantity)) errors.Add("Количество поддерживает не более 4 знаков после запятой.");
        if (!target.PersonBeforeId.HasValue) errors.Add("Укажите лицо ДО.");
        if (!target.PersonAfterId.HasValue) errors.Add("Укажите лицо ПОСЛЕ.");
        if (target.Description?.Length > 300) errors.Add("Примечание не может превышать 300 символов.");
        return errors;
    }

    private static bool MoneyScale(decimal value) => value % 0.0001m == 0;

    /// <summary>Возвращает все актуальные предупреждения без записи в БД.</summary>
    public static IReadOnlyCollection<TransactionWarningKind> Warnings(FinancialTransaction target)
    {
        var warnings = new List<TransactionWarningKind>();
        if (!target.BasisDocumentId.HasValue) warnings.Add(TransactionWarningKind.Basis);
        if (!target.ProofDocumentId.HasValue) warnings.Add(TransactionWarningKind.Proof);
        if (!target.ContractDocumentId.HasValue && target.TypeId is not (61 or 62 or 63))
            warnings.Add(TransactionWarningKind.Contract);
        if (!target.StoreBeforeId.HasValue) warnings.Add(TransactionWarningKind.StoreBefore);
        if (!target.StoreAfterId.HasValue) warnings.Add(TransactionWarningKind.StoreAfter);
        return warnings;
    }

    internal static async Task<TransactionWriteResult> SaveCoreAsync(DbManager documents, Employee current,
        TransactionAccess access, FinancialTransaction? original, FinancialTransaction value,
        IReadOnlyCollection<TransactionWarningKind>? acknowledgedWarnings, CancellationToken cancellationToken,
        IReadOnlyCollection<string>? acknowledgedDuplicates = null, bool preserveDocumentCalculation = false,
        Func<CancellationToken, Task<Employee?>>? refreshUser = null)
    {
        var creating = original is null;
        if (creating && !access.CanCreate || !creating && !access.CanEdit)
            throw new UnauthorizedAccessException("Изменение финансовой операции недоступно.");
        if (creating && value.Id != 0 || !creating && (original!.Id <= 0 || original.Id != value.Id))
            throw new FormatException("Изменился код записи или режим создания.");
        var target = value.Clone();
        target.Id = creating ? 0 : original!.Id;
        target.ChangedBy = current.Id;
        target.ChangedAt = null;
        NormalizeForSave(target, preserveDocumentCalculation, original);
        if (Validate(target) is { Count: > 0 } errors) throw new FormatException(string.Join("\n", errors));
        var warnings = Warnings(target);
        if (warnings.Count > 0 && !(acknowledgedWarnings ?? []).ToHashSet().SetEquals(warnings))
            throw new TransactionConfirmationRequiredException(warnings);
        return await documents.RunDbAsync(creating ? SQLQueries.INSERT_ФинансоваяОперация : SQLQueries.SELECT_ФинансоваяОперацияДляЗаписи,
            WriteParameters(target, original?.ChangedAt), async connection =>
        {
            await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            TransactionWriteResult result;
            FinancialTransaction stored;
            try
            {
                if (refreshUser is not null)
                {
                    var fresh = await refreshUser(cancellationToken) ??
                        throw new UnauthorizedAccessException("Не удалось подтвердить сотрудника перед записью.");
                    if (fresh.Id != current.Id) throw new UnauthorizedAccessException("Изменился текущий сотрудник.");
                    current = fresh;
                }
                await RequireGrantAsync(connection, transaction, creating, cancellationToken);
                var type = await connection.QuerySingleOrDefaultAsync<TransactionTypeInfo>(Command(
                    SQLQueries.SELECT_ТипФинансовойОперации, target, transaction, cancellationToken));
                if (type is null || type.Id < 0) throw new FormatException("Выбранный тип операции недоступен.");
                if (!access.CanWriteGroup(current, type.GroupId, original, target) ||
                    original is not null && !access.CanWriteGroup(current, original.GroupId, original, target))
                    throw new UnauthorizedAccessException("Тип финансовой операции вне области текущей роли.");
                target.GroupId = type.GroupId;
                if (target.ProofDocumentId is > 0)
                {
                    var documentId = target.ProofDocumentId.Value;
                    var duplicates = await TransactionCreationRules.DuplicatesAsync(connection, transaction, documentId,
                        creating ? 0 : original!.Id, cancellationToken);
                    if (duplicates.Count > 0 && acknowledgedDuplicates?.Contains(
                        TransactionDuplicateConfirmationRequiredException.CompositionToken(documentId, duplicates)) != true)
                        throw new TransactionDuplicateConfirmationRequiredException(
                            new Dictionary<int, IReadOnlyList<int>> { [documentId] = duplicates });
                }
                var id = target.Id;
                if (!creating)
                {
                    var currentRow = await ReadAsync(connection, transaction, current.Id,id, true, cancellationToken);
                    if (currentRow is null)
                    {
                        await transaction.RollbackAsync(CancellationToken.None);
                        return new() { Status = TransactionWriteStatus.NotFound, Id = id };
                    }
                    if (!SameSnapshot(currentRow, original!))
                    {
                        await transaction.RollbackAsync(CancellationToken.None);
                        return new() { Status = TransactionWriteStatus.Conflict, Id = id };
                    }
                    var changed = BusinessFields.Where(field => !Equals(field.Read(original!), field.Read(target)))
                        .Select(field => field.Name).ToArray();
                    if (changed.Length == 0) throw new FormatException("Нет изменений финансовой операции.");
                    var sql = SQLQueries.UpdateFinancialOperation(changed);
                    var count = await connection.ExecuteScalarAsync<int>(Command(sql,
                        WriteParameters(target, original!.ChangedAt), transaction, cancellationToken));
                    if (count != 1) throw new InvalidOperationException("Не подтверждено изменение одной записи.");
                }
                else
                {
                    id = await connection.ExecuteScalarAsync<int>(Command(SQLQueries.INSERT_ФинансоваяОперация,
                        WriteParameters(target, null), transaction, cancellationToken));
                    if (id <= 0) throw new InvalidOperationException("Не получен код финансовой операции.");
                }
                result = new() { Status = TransactionWriteStatus.Saved, Id = id };
                stored = await ReadAsync(connection, transaction, current.Id,id, false, cancellationToken) ??
                    throw new InvalidOperationException("Созданная запись не найдена до commit.");
                if (!SameBusiness(stored, target) || stored.ChangedBy != current.Id || !stored.ChangedAt.HasValue)
                    throw new InvalidOperationException("Запись не совпала с подтверждённым вводом.");
            }
            catch
            {
                await RollbackAsync(transaction);
                throw;
            }
            try { await transaction.CommitAsync(CancellationToken.None); }
            catch (Exception error) { throw new TransactionCommitUnknownException(result.Id, creating, error); }
            try
            {
                var saved = await ReadAsync(connection, null, current.Id,result.Id, false, CancellationToken.None);
                return saved is null ? result with { Status = TransactionWriteStatus.ReadFailed } : result with { Transaction = saved };
            }
            catch (Exception)
            {
                return result with { Status = TransactionWriteStatus.ReadFailed };
            }
        });
    }

    internal static async Task<TransactionWriteResult> DeleteCoreAsync(DbManager documents, Employee current,
        TransactionAccess access, FinancialTransaction original, CancellationToken cancellationToken,
        Func<CancellationToken, Task<Employee?>>? refreshUser = null)
    {
        if (current.Id <= 0 || !access.CanDelete)
            throw new UnauthorizedAccessException("Удаление финансовой операции недоступно.");
        return await documents.RunDbAsync(SQLQueries.DELETE_ФинансоваяОперация, original, async connection =>
        {
            await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            try
            {
                if (refreshUser is not null)
                {
                    var fresh = await refreshUser(cancellationToken) ??
                        throw new UnauthorizedAccessException("Не удалось подтвердить сотрудника перед удалением.");
                    if (fresh.Id != current.Id) throw new UnauthorizedAccessException("Изменился текущий сотрудник.");
                    current = fresh;
                }
                await RequireGrantAsync(connection, transaction, false, cancellationToken, deleting: true);
                var currentRow = await ReadAsync(connection, transaction, current.Id,original.Id, true, cancellationToken);
                if (currentRow is null)
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                    return new TransactionWriteResult { Status = TransactionWriteStatus.NotFound, Id = original.Id };
                }
                if (!SameSnapshot(currentRow, original))
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                    return new TransactionWriteResult { Status = TransactionWriteStatus.Conflict, Id = original.Id };
                }
                if (!access.CanWriteGroup(current, currentRow.GroupId, original, currentRow))
                    throw new UnauthorizedAccessException("Тип финансовой операции вне области текущей роли.");
                var count = await connection.ExecuteScalarAsync<int>(Command(SQLQueries.DELETE_ФинансоваяОперация,
                    new { original.Id }, transaction, cancellationToken));
                if (count != 1) throw new InvalidOperationException("Не подтверждено удаление одной записи.");
                if (await ReadAsync(connection, transaction, current.Id,original.Id, false, cancellationToken) is not null)
                    throw new InvalidOperationException("Запись осталась доступна после удаления.");
            }
            catch
            {
                await RollbackAsync(transaction);
                throw;
            }
            try { await transaction.CommitAsync(CancellationToken.None); }
            catch (Exception error) { throw new TransactionCommitUnknownException(original.Id, false, error); }
            return new TransactionWriteResult { Status = TransactionWriteStatus.Deleted, Id = original.Id };
        });
    }

    private static async Task ValidateChangedPersonsAsync(DbManager people, FinancialTransaction? original,
        FinancialTransaction target, CancellationToken token)
    {
        var ids = new[]
        {
            original?.PersonBeforeId == target.PersonBeforeId ? null : target.PersonBeforeId,
            original?.PersonAfterId == target.PersonAfterId ? null : target.PersonAfterId
        }.Where(id => id.HasValue).Select(id => id!.Value).Distinct().ToArray();
        foreach (var id in ids)
        {
            var rows = await people.QueryRequiredAsync<PersonLookup>(SQLQueries.SELECT_ЛицоПоИдентификатору,
                new { Id = id }, token);
            if (rows.SingleOrDefault() is null) throw new UnauthorizedAccessException("Выбранное лицо недоступно.");
        }
    }

    private static async Task ValidateChangedDocumentsAsync(DbManager documents, FinancialTransaction? original,
        FinancialTransaction target, CancellationToken token)
    {
        var contextChanged = original is null || original.TypeId != target.TypeId ||
            original.PersonBeforeId != target.PersonBeforeId || original.PersonAfterId != target.PersonAfterId;
        var fields = new[]
        {
            (TransactionDocumentKind.Basis, target.BasisDocumentId, original?.BasisDocumentId),
            (TransactionDocumentKind.Proof, target.ProofDocumentId, original?.ProofDocumentId),
            (TransactionDocumentKind.Contract, target.ContractDocumentId, original?.ContractDocumentId),
            (TransactionDocumentKind.Annex, target.AnnexDocumentId, original?.AnnexDocumentId)
        };
        foreach (var field in fields)
        {
            if (field.Item2 is not int id ||
                !contextChanged && field.Item2 == field.Item3 &&
                !(field.Item1 == TransactionDocumentKind.Annex && original?.ContractDocumentId != target.ContractDocumentId))
                continue;
            var rows = await TransactionDocuments.SearchAsync(documents, new TransactionDocumentScope
            {
                Kind = field.Item1,
                TransactionTypeId = target.TypeId,
                PersonBeforeId = target.PersonBeforeId,
                PersonAfterId = target.PersonAfterId,
                ContractDocumentId = target.ContractDocumentId
            }, "", id, 1, token);
            if (rows.SingleOrDefault() is null)
                throw new UnauthorizedAccessException("Документ не соответствует текущему типу, сторонам или связи договора.");
        }
    }

    private static async Task ValidateChangedStoresAsync(DbManager people,
        FinancialTransaction? original, FinancialTransaction target, CancellationToken token,
        bool preserveDocumentCalculation = false)
    {
        var contextChanged = original is null || original.TypeId != target.TypeId || original.Date != target.Date ||
            original.CurrencyId != target.CurrencyId || original.ResourceId != target.ResourceId ||
            original.PersonBeforeId != target.PersonBeforeId || original.PersonAfterId != target.PersonAfterId;
        foreach (var before in new[] { true, false })
        {
            var id = before ? target.StoreBeforeId : target.StoreAfterId;
            var previous = before ? original?.StoreBeforeId : original?.StoreAfterId;
            if (id is null || !contextChanged && id == previous) continue;
            var systemStore = id is (int)Склады.Деньги_в_пути or (int)Склады.Потери;
            var allowedSide = id != (int)Склады.Потери || !before;
            var allowedOperation = id == (int)Склады.Деньги_в_пути ? target.GroupId == 1 :
                target.GroupId == 1 || target.TypeId == (int)ТипыТранзакций.Перемещение;
            if (systemStore && allowedSide && allowedOperation) continue;
            if (id < 0) throw new UnauthorizedAccessException("Произвольный служебный склад недопустим.");
            var scope = new TransactionStoreScope
            {
                PersonId = before ? target.PersonBeforeId : target.PersonAfterId,
                KeeperId = before ? target.KeeperBeforeId : target.KeeperAfterId,
                ResourceId = target.ResourceId,
                Day = target.Date ?? DateTime.Today
            };
            var rows = await TransactionParties.StoresAsync(people, scope, "", id.Value, 1, token);
            if (rows.SingleOrDefault() is null)
                throw new UnauthorizedAccessException("Склад не соответствует текущей стороне, дате, ресурсу или типу.");
        }
    }

    private static async Task ValidateChangedProjectsAsync(DbManager people, DbManager users, Employee current,
        TransactionAccess access, FinancialTransaction? original, FinancialTransaction target, CancellationToken token)
    {
        var ids = new[]
        {
            original?.ProjectBeforeId == target.ProjectBeforeId ? null : target.ProjectBeforeId,
            original?.ProjectAfterId == target.ProjectAfterId ? null : target.ProjectAfterId
        }.Where(id => id.HasValue).Select(id => id!.Value).Distinct().ToArray();
        if (ids.Length == 0) return;
        if (!access.CanUseProjects) throw new UnauthorizedAccessException("Изменение проектов недоступно.");
        var directory = new ProjectDirectory(people, users);
        var visible = await directory.Read(current.Id, ProjectArea.Full, ProjectRead.Selected, token, ids: ids);
        if (visible.Select(x => x.Id).Distinct().Count() != ids.Length)
            throw new UnauthorizedAccessException("Выбранный бизнес-проект недоступен.");
    }

    private static async Task RequireGrantAsync(DbConnection connection, DbTransaction transaction, bool creating,
        CancellationToken token, bool deleting = false)
    {
        var grant = await connection.QuerySingleAsync<TablePermissions>(Command(SQLQueries.TableAccess,
            new { TableName = "dbo.vwТранзакции", BrowseSource = "dbo.vwТранзакции" }, transaction, token));
        var allowed = grant.CanBrowse && (deleting ? grant.CanDelete : creating ? grant.CanInsert : grant.CanUpdate);
        if (!allowed) throw new UnauthorizedAccessException("Право на финансовую операцию отозвано.");
    }

    private static (string Name, Func<FinancialTransaction, object?> Read) Field(string name,
        Func<FinancialTransaction, object?> read) => (name, read);

    private static bool SameBusiness(FinancialTransaction left, FinancialTransaction right) =>
        BusinessFields.All(field => Equals(field.Read(left), field.Read(right)));

    private static bool SameSnapshot(FinancialTransaction left, FinancialTransaction right) =>
        left.Id == right.Id && left.GroupId == right.GroupId && left.ChangedBy == right.ChangedBy &&
        left.ChangedAt == right.ChangedAt && left.InvoiceDocumentId == right.InvoiceDocumentId &&
        left.KeeperBeforeId == right.KeeperBeforeId && left.KeeperAfterId == right.KeeperAfterId &&
        SameBusiness(left, right);

    private static CommandDefinition Command(string sql, object parameters, DbTransaction transaction,
        CancellationToken cancellationToken) => new(sql, parameters, transaction, commandType: CommandType.Text,
        cancellationToken: cancellationToken);

    private static Task<FinancialTransaction?> ReadAsync(DbConnection connection, DbTransaction? transaction,
        int actor, int id, bool locked, CancellationToken token) => connection.QuerySingleOrDefaultAsync<FinancialTransaction>(
        new CommandDefinition((locked ? SQLQueries.SELECT_ФинансоваяОперацияДляЗаписи :
            SQLQueries.SELECT_ФинансоваяОперацияПоИд) + " AND @Actor>0",
            new { Id = id, Actor = actor }, transaction, commandType: CommandType.Text, cancellationToken: token));

    private static async Task RollbackAsync(DbTransaction transaction)
    {
        try { await transaction.RollbackAsync(CancellationToken.None); }
        catch (Exception error) { throw new TransactionCommitUnknownException(0, false, error); }
    }

    private static object WriteParameters(FinancialTransaction target, DateTime? originalChangedAt) => new
    {
        target.Id, target.TypeId, target.Date, target.BasisDocumentId, target.ProofDocumentId,
        target.ContractDocumentId, target.AnnexDocumentId, target.PersonBeforeId, target.PersonAfterId,
        target.StoreBeforeId, target.StoreAfterId, target.ProjectBeforeId, target.ProjectAfterId,
        target.AmountRub, target.CurrencyId, target.Amount, target.ResourceId, target.Quantity,
        target.Description, target.ChangedBy, ChangedAt = originalChangedAt
    };
}
