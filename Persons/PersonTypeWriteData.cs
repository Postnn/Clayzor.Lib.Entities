using System.Data;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.PersonTypes;
using Dapper;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Исход атомарной записи типов лица.</summary>
public enum PersonTypeSaveStatus
{
    /// <summary>Разность записана.</summary>
    Saved,
    /// <summary>Актуальный набор уже совпадает.</summary>
    NoChanges,
    /// <summary>Доступ, обязательность или допустимость не подтверждены.</summary>
    Denied,
    /// <summary>Другое окно изменило видимый исходный набор.</summary>
    Conflict
}

/// <summary>Параметры записи видимой разности типов.</summary>
public sealed record PersonTypeWriteRequest(int PersonId, int PersonType, int CurrentEmployeeId,
    IReadOnlyList<int> ExpectedVisibleIds, IReadOnlyList<int> DesiredVisibleIds,
    int MinLevelChecked = 0, int MinLevelNotChecked = 0);

/// <summary>Записывает только разность типов через штатную процедуру в одной транзакции.</summary>
public static class PersonTypeWriteData
{
    /// <summary>Проверяет актуальный снимок и права, затем добавляет/снимает только изменённые типы.</summary>
    public static Task<PersonTypeSaveStatus> SaveAsync(DbManager db, PersonTypeWriteRequest request,
        CancellationToken cancellationToken = default) =>
        SaveCoreAsync(db, request, null, cancellationToken);

    internal static bool AllowsEditor(PersonDossierSection section) =>
        section.ViewName == "PersonTypes" && string.Equals(section.ListEditCommand?.Trim(), "choosetypes", StringComparison.OrdinalIgnoreCase);

    internal static async Task<(int[] Expected, AvailablePersonType[] Options)?> ReadEditorAsync(
        DbManager db, int personId, int personType, int sectionId, CancellationToken token)
    {
        var access = await PersonAccessData.ReadSnapshotAsync(db, personId, token);
        if (access is null || access.PersonId != personId || access.PersonType != personType) return null;
        var section = (await db.QueryRequiredAsync<PersonDossierSection>(SQLQueries.SELECT_PersonDossierSections,
            new { PersonType = personType }, token)).SingleOrDefault(x => x.Id == sectionId && AllowsEditor(x));
        if (section is null || !PersonAccessPolicy.CanUseSection(access.Level, access.Verified,
            section.MinLevelChecked, section.MinLevelNotChecked)) return null;
        var current = await db.QueryRequiredAsync<AssignmentRow>(SQLQueries.SELECT_PersonTypeWriteCurrent,
            new { PersonId = personId }, token);
        var options = await db.QueryRequiredAsync<AvailablePersonType>(SQLQueries.SELECT_AvailablePersonTypes,
            new { ThemeIds = (string?)null, Catalog = (int?)null }, token);
        return (current.Where(x => x.Visible && x.EmployeeId == 0).Select(x => x.TypeId).Distinct().ToArray(),
            options.DistinctBy(x => x.Id).ToArray());
    }

    internal static Task<PersonTypeSaveStatus> SaveDossierAsync(DbManager db, PersonTypeWriteRequest request,
        int sectionId, CancellationToken token) => SaveCoreAsync(db, request, sectionId, token);

    private static async Task<PersonTypeSaveStatus> SaveCoreAsync(DbManager db, PersonTypeWriteRequest request,
        int? sectionId, CancellationToken cancellationToken)
    {
        var expected = request.ExpectedVisibleIds.Distinct().ToArray();
        var desired = request.DesiredVisibleIds.Distinct().ToArray();
        if (request.PersonId <= 0 || request.CurrentEmployeeId <= 0 ||
            expected.Concat(desired).Any(id => id <= 0) || request.PersonType == 1 && desired.Length == 0)
            return PersonTypeSaveStatus.Denied;
        var args = new
        {
            request.PersonId, request.CurrentEmployeeId, Desired = desired
        };
        return await db.RunDbAsync(SQLQueries.BATCH_PersonTypeWrite, args, async connection =>
        {
            using var transaction = connection.BeginTransaction();
            try
            {
                var result = await SaveInTransactionAsync(connection, transaction, request, cancellationToken, sectionId);
                if (result is PersonTypeSaveStatus.Saved or PersonTypeSaveStatus.NoChanges) transaction.Commit();
                else transaction.Rollback();
                return result;
            }
            catch
            {
                transaction.Rollback();
                throw;
            }
        });
    }

    internal static async Task<PersonTypeSaveStatus> SaveInTransactionAsync(
        System.Data.Common.DbConnection connection, System.Data.Common.DbTransaction transaction,
        PersonTypeWriteRequest request, CancellationToken cancellationToken, int? sectionId = null)
    {
        var expected = request.ExpectedVisibleIds.Distinct().ToArray();
        var desired = request.DesiredVisibleIds.Distinct().ToArray();
        if (request.PersonId <= 0 || request.CurrentEmployeeId <= 0 ||
            expected.Concat(desired).Any(id => id <= 0) || request.PersonType == 1 && desired.Length == 0)
            return PersonTypeSaveStatus.Denied;
        var current = (await connection.QueryAsync<AssignmentRow>(new CommandDefinition(
            SQLQueries.SELECT_PersonTypeWriteCurrent, new { request.PersonId }, transaction,
            cancellationToken: cancellationToken))).ToArray();
        var access = (await connection.QueryAsync<AccessRow>(new CommandDefinition(
            SQLQueries.SELECT_PersonAccessSnapshot, new { PersonId = request.PersonId, CardId = 0 }, transaction,
            cancellationToken: cancellationToken))).SingleOrDefault();
        if (access is null || access.PersonType != request.PersonType || access.PersonType is not (1 or 2) ||
            access.AccessLevel is < 1 or > 4 || !PersonAccessPolicy.CanUseSection((PersonAccessLevel)access.AccessLevel, access.Verified,
                request.MinLevelChecked, request.MinLevelNotChecked)) return PersonTypeSaveStatus.Denied;
        if (sectionId.HasValue)
        {
            var definition = (await connection.QueryAsync<PersonDossierSection>(new CommandDefinition(
                SQLQueries.SELECT_PersonDossierSections, new { access.PersonType }, transaction,
                cancellationToken: cancellationToken))).SingleOrDefault(x => x.Id == sectionId && AllowsEditor(x));
            if (definition is null || !PersonAccessPolicy.CanUseSection((PersonAccessLevel)access.AccessLevel,
                access.Verified, definition.MinLevelChecked, definition.MinLevelNotChecked))
                return PersonTypeSaveStatus.Denied;
        }
        var visible = current.Where(row => row.EmployeeId == 0 && row.Visible).Select(row => row.TypeId).ToArray();
        if (visible.Except(expected).Any() || expected.Except(visible).Any()) return PersonTypeSaveStatus.Conflict;
        if (desired.Length > 0)
        {
            var allowed = (await connection.QueryAsync<int>(new CommandDefinition(
                SQLQueries.SELECT_PersonTypeWriteAllowed, new { Desired = desired }, transaction,
                cancellationToken: cancellationToken))).Distinct().ToArray();
            if (allowed.Length != desired.Length) return PersonTypeSaveStatus.Denied;
        }
        var remove = visible.Except(desired).Order().ToArray();
        var add = desired.Except(visible).Order().ToArray();
        foreach (var typeId in remove)
            await Execute(connection, transaction, request.PersonId, typeId, 2, cancellationToken);
        foreach (var typeId in add)
            await Execute(connection, transaction, request.PersonId, typeId, 1, cancellationToken);
        return remove.Length + add.Length == 0 ? PersonTypeSaveStatus.NoChanges : PersonTypeSaveStatus.Saved;
    }

    private static Task Execute(System.Data.Common.DbConnection connection, System.Data.Common.DbTransaction transaction,
        int personId, int typeId, int action, CancellationToken token) =>
        connection.ExecuteAsync(new CommandDefinition(SQLQueries.SP_PersonTypeWrite,
            new { КодЛица = personId, КодТипаЛица = typeId, WhatDo = action }, transaction,
            commandType: CommandType.StoredProcedure, cancellationToken: token));

    private sealed class AssignmentRow
    {
        public int TypeId { get; set; }
        public int EmployeeId { get; set; }
        public bool Visible { get; set; }
    }

    private sealed class AccessRow
    {
        /// <summary>Фактический вид лица из снимка внутри транзакции.</summary>
        public int PersonType { get; set; }
        public int AccessLevel { get; set; }
        public bool Verified { get; set; }
    }
}
