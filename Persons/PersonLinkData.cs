using System.Data;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Dapper;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Допустимый тип связи и обязательные виды его сторон.</summary>
public sealed class PersonLinkTypeOption
{
    /// <summary>Фиксированный код типа.</summary>
    public ТипыСвязейЛиц Id { get; set; }
    /// <summary>Требуемый вид родителя.</summary>
    public int ParentType { get; set; }
    /// <summary>Требуемый вид потомка.</summary>
    public int ChildType { get; set; }
    /// <summary>Подпись родителя.</summary>
    public string ParentName { get; set; } = "";
    /// <summary>Подпись потомка.</summary>
    public string ChildName { get; set; } = "";
}

/// <summary>Снимок редактируемой связи; дата До на экране включительна.</summary>
public sealed record PersonLinkSnapshot(int Id, ТипыСвязейЛиц TypeId, int ParentId, int ChildId,
    string ParentName, string ChildName, int ParentType, int ChildType, DateTime? From, DateTime? To,
    string Description, int Parameter, int? ChangedBy = null, DateTime? ChangedAt = null);

/// <summary>Результат входа в редактор с фактическим списком типов.</summary>
public sealed record PersonLinkLoadResult(IReadOnlyList<PersonLinkTypeOption> Types, PersonLinkSnapshot Link);

/// <summary>Параметры одной подтверждённой записи связи.</summary>
public sealed record PersonLinkWriteRequest(int Id, ТипыСвязейЛиц TypeId, int ParentId, int ChildId,
    DateTime? From, DateTime? To, string? Description, int Parameter, int FixedPersonId, bool FixedParent,
    PersonLinkSnapshot? Original);

/// <summary>Параметры удаления только той записи и ориентации, которые были загружены с сервера.</summary>
public sealed record PersonLinkDeleteRequest(int Id, PersonLinkSnapshot Original, int FixedPersonId, bool FixedParent);

/// <summary>Исход записи связи.</summary>
public enum PersonLinkWriteStatus
{
    /// <summary>Изменение подтверждено.</summary>
    Saved,
    /// <summary>Точное значение уже существует, повторная запись не выполнялась.</summary>
    NoChanges,
    /// <summary>Вход, личность, доступ или пара не подтверждены.</summary>
    Denied,
    /// <summary>Запись изменилась или исчезла после открытия.</summary>
    Conflict,
    /// <summary>Удаление запрещено из-за привязанных контактов.</summary>
    HasContacts,
    /// <summary>Запись удалена.</summary>
    Deleted
}

/// <summary>Результат записи с постоянным кодом связи.</summary>
public sealed record PersonLinkWriteResult(PersonLinkWriteStatus Status, int LinkId);

/// <summary>Читает и атомарно записывает связь лиц через подтверждённую legacy-процедуру.</summary>
public static class PersonLinkData
{
    private static readonly DateTime MinDate = new(1980, 1, 1);
    private static readonly DateTime MaxDate = new(2050, 1, 1);
    private const int MinLevel = (int)PersonAccessLevel.ResponsibleForPerson;

    /// <summary>Возвращает все четыре подтверждённых типа связи.</summary>
    public static async Task<IReadOnlyList<PersonLinkTypeOption>> ReadTypesAsync(DbManager db,
        CancellationToken cancellationToken = default) =>
        (await db.QueryRequiredAsync<PersonLinkTypeOption>(SQLQueries.SELECT_PersonLinkTypes,
            null, cancellationToken)).ToArray();

    /// <summary>Загружает существующую связь либо новую пару с одной фиксированной стороной.</summary>
    public static async Task<PersonLinkLoadResult?> ReadAsync(DbManager db, int id, int? parentId,
        int? childId, ТипыСвязейЛиц? typeId, CancellationToken cancellationToken = default)
    {
        var types = await ReadTypesAsync(db, cancellationToken);
        if (id > 0)
        {
            var row = (await db.QueryRequiredAsync<LinkRow>(SQLQueries.SELECT_PersonLinkById,
                new { Id = id, MinLevel }, cancellationToken)).SingleOrDefault();
            return row is null ? null : new(types, row.ToSnapshot());
        }
        if (id != 0 || parentId is null && childId is null || typeId is null) return null;
        var type = types.SingleOrDefault(item => item.Id == typeId.Value);
        if (type is null || parentId is <= 0 || childId is <= 0) return null;
        var sides = (await db.QueryRequiredAsync<SideRow>(SQLQueries.SELECT_PersonLinkSides,
            new { ParentId = parentId, ChildId = childId, MinLevel }, cancellationToken)).ToArray();
        var parent = sides.SingleOrDefault(row => row.PersonId == parentId);
        var child = sides.SingleOrDefault(row => row.PersonId == childId);
        if (parentId.HasValue && parent is null || childId.HasValue && child is null ||
            parent is not null && parent.PersonType != type.ParentType ||
            child is not null && child.PersonType != type.ChildType) return null;
        return new(types, new(0, type.Id, parentId ?? 0, childId ?? 0, parent?.Name ?? "", child?.Name ?? "",
            parent?.PersonType ?? type.ParentType, child?.PersonType ?? type.ChildType, null, null, "", 0));
    }

    /// <summary>Проверяет свежую Windows-личность, текущую пару и права перед одной вставкой или изменением.</summary>
    public static async Task<PersonLinkWriteResult> SaveAsync(DbManager persons, DbManager users,
        string? windowsPrincipal, PersonLinkWriteRequest request, CancellationToken cancellationToken = default)
    {
        if (!ValidInput(request) || await Employee.GetCurrentAsync(users, windowsPrincipal, cancellationToken) is not { Id: > 0 })
            return new(PersonLinkWriteStatus.Denied, request.Id);
        return await persons.RunDbAsync<PersonLinkWriteResult>(SQLQueries.BATCH_PersonLinkWrite, request, async connection =>
        {
            using var transaction = connection.BeginTransaction();
            var rollbackAttempted = false;
            try
            {
                var result = await SaveInTransactionAsync(connection, transaction, request, cancellationToken);
                if (result.Status is PersonLinkWriteStatus.Saved or PersonLinkWriteStatus.NoChanges)
                    Commit(transaction, ref rollbackAttempted);
                else
                    Rollback(transaction, result.Status.ToString(),
                        new InvalidOperationException($"Операция отклонена: {result.Status}."), ref rollbackAttempted);
                return result;
            }
            catch (Exception operationError) when (operationError is not PersonSaveUnknownOutcomeException)
            {
                Rollback(transaction, "Rollback", operationError, ref rollbackAttempted);
                throw;
            }
        });
    }

    internal static async Task<PersonLinkWriteResult> SaveInTransactionAsync(
        System.Data.Common.DbConnection connection, System.Data.Common.DbTransaction transaction,
        PersonLinkWriteRequest request, CancellationToken cancellationToken)
    {
        if (!ValidInput(request)) return new(PersonLinkWriteStatus.Denied, request.Id);
        var current = request.Id > 0 ? await ReadCurrentAsync(connection, transaction, request.Id, cancellationToken) : null;
        if (request.Id > 0 && (current is null || !MatchesOriginal(current, request.Original!, request)))
            return new(PersonLinkWriteStatus.Conflict, request.Id);
        var type = await ReadTypeAsync(connection, transaction, request.TypeId, cancellationToken);
        var sides = await ReadSidesAsync(connection, transaction, request.ParentId, request.ChildId, cancellationToken);
        if (type is null || !ValidPair(type, sides, request.ParentId, request.ChildId))
            return new(PersonLinkWriteStatus.Denied, request.Id);
        var values = StorageValues(request);
        if (request.Id == 0)
        {
            var duplicate = await connection.QuerySingleOrDefaultAsync<int?>(new CommandDefinition(
                SQLQueries.SELECT_PersonLinkDuplicate, values, transaction, cancellationToken: cancellationToken));
            if (duplicate is > 0) return new(PersonLinkWriteStatus.NoChanges, duplicate.Value);
        }
        else if (current!.StorageFrom == values.From && current.StorageTo == values.To &&
            current.Description == values.Description && current.Parameter == values.Parameter &&
            current.TypeId == request.TypeId && current.ParentId == request.ParentId && current.ChildId == request.ChildId)
            return new(PersonLinkWriteStatus.NoChanges, request.Id);
        cancellationToken.ThrowIfCancellationRequested();
        await ExecuteAsync(connection, transaction, request.Id == 0 ? 0 : 1, request.Id, values, cancellationToken);
        var linkId = request.Id;
        if (linkId == 0)
            linkId = await connection.QuerySingleOrDefaultAsync<int?>(new CommandDefinition(
                SQLQueries.SELECT_PersonLinkInsertedId, values, transaction, cancellationToken: cancellationToken)) ?? 0;
        return linkId > 0 ? new(PersonLinkWriteStatus.Saved, linkId)
            : new(PersonLinkWriteStatus.Conflict, 0);
    }

    /// <summary>Удаляет связь только после свежей проверки исходного снимка и отсутствия контактов.</summary>
    public static async Task<PersonLinkWriteResult> DeleteAsync(DbManager persons, DbManager users,
        string? windowsPrincipal, PersonLinkDeleteRequest request, CancellationToken cancellationToken = default)
    {
        if (request.Id <= 0 || request.Original.Id != request.Id || !ValidFixedSide(request.Original.ParentId,
                request.Original.ChildId, request.FixedPersonId, request.FixedParent) ||
            await Employee.GetCurrentAsync(users, windowsPrincipal, cancellationToken) is not { Id: > 0 })
            return new(PersonLinkWriteStatus.Denied, request.Id);
        return await persons.RunDbAsync<PersonLinkWriteResult>(SQLQueries.BATCH_PersonLinkWrite, request, async connection =>
        {
            using var transaction = connection.BeginTransaction();
            var rollbackAttempted = false;
            try
            {
                var current = await ReadCurrentAsync(connection, transaction, request.Id, cancellationToken);
                if (current is null || !MatchesOriginal(current, request.Original, request.FixedPersonId, request.FixedParent))
                {
                    Rollback(transaction, "Conflict", new InvalidOperationException("Связь изменилась после открытия."), ref rollbackAttempted);
                    return new(PersonLinkWriteStatus.Conflict, request.Id);
                }
                var contacts = await connection.QuerySingleAsync<int>(new CommandDefinition(
                    SQLQueries.COUNT_PersonLinkContacts, new { request.Id }, transaction,
                    cancellationToken: cancellationToken));
                if (contacts != 0)
                {
                    Rollback(transaction, "HasContacts", new InvalidOperationException("Удаление запрещено из-за контактов."), ref rollbackAttempted);
                    return new(PersonLinkWriteStatus.HasContacts, request.Id);
                }
                cancellationToken.ThrowIfCancellationRequested();
                await ExecuteAsync(connection, transaction, 2, request.Id,
                    StorageValues(current), cancellationToken);
                Commit(transaction, ref rollbackAttempted);
                return new(PersonLinkWriteStatus.Deleted, request.Id);
            }
            catch (Exception operationError) when (operationError is not PersonSaveUnknownOutcomeException)
            {
                Rollback(transaction, "Rollback", operationError, ref rollbackAttempted);
                throw;
            }
        });
    }

    private static void Commit(System.Data.Common.DbTransaction transaction, ref bool rollbackAttempted)
    {
        try { transaction.Commit(); }
        catch (Exception commitError)
        {
            Exception? rollbackError = null;
            if (!rollbackAttempted)
            {
                rollbackAttempted = true;
                try { transaction.Rollback(); }
                catch (Exception error) { rollbackError = error; }
            }
            throw new PersonSaveUnknownOutcomeException("Commit", commitError, rollbackError);
        }
    }

    private static void Rollback(System.Data.Common.DbTransaction transaction, string stage,
        Exception operationError, ref bool rollbackAttempted)
    {
        if (rollbackAttempted) return;
        rollbackAttempted = true;
        try { transaction.Rollback(); }
        catch (Exception rollbackError)
        {
            throw new PersonSaveUnknownOutcomeException(stage, operationError, rollbackError);
        }
    }

    private static bool ValidInput(PersonLinkWriteRequest request)
    {
        if (request.To?.Date == DateTime.MaxValue.Date ||
            request.ParentId <= 0 || request.ChildId <= 0 || !Enum.IsDefined(request.TypeId) ||
            request.Description?.Length > 300 || request.From.HasValue && request.To.HasValue &&
            request.From.Value.Date >= request.To.Value.Date || request.Parameter is < 0 or > 2 ||
            request.TypeId != ТипыСвязейЛиц.Место_работы_Работник && request.Parameter != 0 ||
            !ValidFixedSide(request.ParentId, request.ChildId, request.FixedPersonId, request.FixedParent)) return false;
        if (request.Id == 0) return request.Original is null;
        return request.Original is not null && request.Original.Id == request.Id &&
            ValidFixedSide(request.Original.ParentId, request.Original.ChildId, request.FixedPersonId, request.FixedParent);
    }

    private static bool ValidFixedSide(int parentId, int childId, int fixedId, bool parent) =>
        fixedId > 0 && fixedId == (parent ? parentId : childId);

    private static bool ValidPair(PersonLinkTypeOption type, IReadOnlyList<SideRow> sides, int parentId, int childId)
    {
        var parent = sides.SingleOrDefault(row => row.PersonId == parentId);
        var child = sides.SingleOrDefault(row => row.PersonId == childId);
        return parent is not null && child is not null && parent.PersonType == type.ParentType && child.PersonType == type.ChildType;
    }

    private static bool MatchesOriginal(LinkRow current, PersonLinkSnapshot original, PersonLinkWriteRequest request) =>
        MatchesOriginal(current, original, request.FixedPersonId, request.FixedParent);

    private static bool MatchesOriginal(LinkRow current, PersonLinkSnapshot original, int fixedId, bool fixedParent)
    {
        var snapshot = current.ToSnapshot();
        return snapshot == original && (fixedParent ? current.ParentId : current.ChildId) == fixedId;
    }

    private static async Task<LinkRow?> ReadCurrentAsync(System.Data.Common.DbConnection connection,
        System.Data.Common.DbTransaction transaction, int id, CancellationToken token) =>
        (await connection.QueryAsync<LinkRow>(new CommandDefinition(SQLQueries.SELECT_PersonLinkWriteCurrent,
            new { Id = id, MinLevel }, transaction, cancellationToken: token))).SingleOrDefault();

    private static async Task<PersonLinkTypeOption?> ReadTypeAsync(System.Data.Common.DbConnection connection,
        System.Data.Common.DbTransaction transaction, ТипыСвязейЛиц typeId, CancellationToken token) =>
        (await connection.QueryAsync<PersonLinkTypeOption>(new CommandDefinition(SQLQueries.SELECT_PersonLinkType,
            new { TypeId = (int)typeId }, transaction, cancellationToken: token))).SingleOrDefault();

    private static async Task<SideRow[]> ReadSidesAsync(System.Data.Common.DbConnection connection,
        System.Data.Common.DbTransaction transaction, int parentId, int childId, CancellationToken token) =>
        (await connection.QueryAsync<SideRow>(new CommandDefinition(SQLQueries.SELECT_PersonLinkSides,
            new { ParentId = parentId, ChildId = childId, MinLevel }, transaction, cancellationToken: token))).ToArray();

    private static PersonLinkStorage StorageValues(PersonLinkWriteRequest request) => new(request.ParentId,
        request.ChildId, (int)request.TypeId, request.From?.Date ?? MinDate, request.To?.Date.AddDays(1) ?? MaxDate,
        request.Description ?? "", request.Parameter);

    private static PersonLinkStorage StorageValues(LinkRow row) => new(row.ParentId, row.ChildId, (int)row.TypeId,
        row.StorageFrom, row.StorageTo, row.Description, row.Parameter);

    private sealed record PersonLinkStorage(int ParentId, int ChildId, int TypeId, DateTime From, DateTime To,
        string Description, int Parameter);

    private static Task ExecuteAsync(System.Data.Common.DbConnection connection,
        System.Data.Common.DbTransaction transaction, int action, int id, PersonLinkStorage values, CancellationToken token) =>
        connection.ExecuteAsync(new CommandDefinition(SQLQueries.SP_PersonLinkWrite, new
        {
            WhatDo = action, КодСвязиЛиц = id, КодЛицаРодителя = values.ParentId,
            КодЛицаПотомка = values.ChildId, КодТипаСвязиЛиц = values.TypeId,
            От = values.From, До = values.To, Описание = values.Description, Параметр = values.Parameter
        }, transaction, commandType: CommandType.StoredProcedure, cancellationToken: token));

    private sealed class LinkRow
    {
        public int Id { get; set; }
        public ТипыСвязейЛиц TypeId { get; set; }
        public int ParentId { get; set; }
        public int ChildId { get; set; }
        public DateTime StorageFrom { get; set; }
        public DateTime StorageTo { get; set; }
        public string Description { get; set; } = "";
        public int Parameter { get; set; }
        public int? ChangedBy { get; set; }
        public DateTime? ChangedAt { get; set; }
        public string ParentName { get; set; } = "";
        public string ChildName { get; set; } = "";
        public int ParentType { get; set; }
        public int ChildType { get; set; }

        public PersonLinkSnapshot ToSnapshot() => new(Id, TypeId, ParentId, ChildId, ParentName, ChildName,
            ParentType, ChildType, StorageFrom == MinDate ? null : DateTime.SpecifyKind(StorageFrom.Date, DateTimeKind.Unspecified),
            StorageTo == MaxDate ? null : DateTime.SpecifyKind(StorageTo.Date.AddDays(-1), DateTimeKind.Unspecified),
            Description, Parameter, ChangedBy, ChangedAt);
    }

    private sealed class SideRow
    {
        public int PersonId { get; set; }
        public string Name { get; set; } = "";
        public int PersonType { get; set; }
    }
}

/// <summary>Запись справочника падежей.</summary>
public sealed class PersonWordCase
{
    /// <summary>Код записи.</summary>
    public int Id { get; set; }
    /// <summary>Именительный падеж.</summary>
    public string Nominative { get; set; } = "";
    /// <summary>Родительный падеж.</summary>
    public string Genitive { get; set; } = "";
    /// <summary>Дательный падеж.</summary>
    public string Dative { get; set; } = "";
}

/// <summary>Разбирает фразу через DS_user и читает Падежи через DS_person без записи.</summary>
public static class PersonCaseData
{
    /// <summary>Возвращает только известные слова; пустой или неизвестный набор не вызывает запись связи.</summary>
    public static async Task<IReadOnlyList<PersonWordCase>> ReadAsync(DbManager persons, DbManager users,
        string? phrase, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(phrase)) return [];
        var words = (await users.QueryRequiredAsync<string>(SQLQueries.SELECT_PersonCaseWords,
            new { Search = phrase }, cancellationToken)).Where(word => !string.IsNullOrWhiteSpace(word)).Distinct().ToArray();
        if (words.Length == 0) return [];
        return (await persons.QueryRequiredAsync<PersonWordCase>(SQLQueries.SELECT_PersonCases,
            new { Words = words }, cancellationToken)).ToArray();
    }
}
