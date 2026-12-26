using System.Data;
using Clayzor.Lib.DALC;
using Dapper;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Исход записи состава ответственных.</summary>
public enum ResponsibleWriteStatus
{
    /// <summary>Разность записана.</summary>
    Saved,
    /// <summary>Набор совпадает.</summary>
    NoChanges,
    /// <summary>Доступ или сотрудники не подтверждены.</summary>
    Denied,
    /// <summary>Состав изменился в другом окне.</summary>
    Conflict
}

/// <summary>Снимок и желаемый состав ответственных одного лица.</summary>
public sealed record ResponsibleMergeRequest(int PersonId, int CurrentEmployeeId,
    IReadOnlyList<int> ExpectedIds, IReadOnlyList<int> DesiredIds);

/// <summary>Записывает разность ответственных и флаг Личное отдельной пары.</summary>
public static class ResponsibleEmployeeWriteData
{
    /// <summary>Заменяет состав без пересоздания неизменённых пар и их признака Личное.</summary>
    public static async Task<ResponsibleWriteStatus> MergeAsync(DbManager db, ResponsibleMergeRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!ValidRequest(request)) return ResponsibleWriteStatus.Denied;
        return await db.RunDbAsync(SQLQueries.BATCH_ResponsibleMerge, request, async connection =>
        {
            using var transaction = connection.BeginTransaction();
            try
            {
                var result = await MergeInTransactionAsync(connection, transaction, request, cancellationToken);
                if (result is ResponsibleWriteStatus.Saved or ResponsibleWriteStatus.NoChanges) transaction.Commit();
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

    internal static async Task<ResponsibleWriteStatus> MergeInTransactionAsync(
        System.Data.Common.DbConnection connection, System.Data.Common.DbTransaction transaction,
        ResponsibleMergeRequest request, CancellationToken cancellationToken)
    {
        if (!ValidRequest(request)) return ResponsibleWriteStatus.Denied;
        var expected = request.ExpectedIds.Distinct().ToArray();
        var desired = request.DesiredIds.Distinct().ToArray();
        var current = (await ReadCurrent(connection, transaction, request.PersonId, cancellationToken)).ToArray();
        if (!await Allowed(connection, transaction, request.PersonId, 2, cancellationToken))
            return ResponsibleWriteStatus.Denied;
        var ids = current.Select(row => row.EmployeeId).ToArray();
        if (ids.Except(expected).Any() || expected.Except(ids).Any()) return ResponsibleWriteStatus.Conflict;
        if (desired.Length > 0)
        {
            var existing = (await connection.QueryAsync<int>(new CommandDefinition(
                SQLQueries.SELECT_ResponsibleEmployeesAllowed, new { request.PersonId, Desired = desired }, transaction,
                cancellationToken: cancellationToken))).Distinct().ToArray();
            if (existing.Length != desired.Length) return ResponsibleWriteStatus.Denied;
        }
        foreach (var id in ids.Except(desired).Order())
            await Execute(connection, transaction, SQLQueries.DELETE_ResponsibleEmployee,
                new { request.PersonId, EmployeeId = id }, cancellationToken);
        foreach (var id in desired.Except(ids).Order())
            await Execute(connection, transaction, SQLQueries.INSERT_ResponsibleEmployee,
                new { request.PersonId, EmployeeId = id }, cancellationToken);
        return ids.Except(desired).Any() || desired.Except(ids).Any()
            ? ResponsibleWriteStatus.Saved : ResponsibleWriteStatus.NoChanges;
    }

    /// <summary>Изменяет Личное только у существующей пары после свежей проверки уровня не ниже 2.</summary>
    public static async Task<bool> SetPersonalAsync(DbManager db, int personId, int employeeId, bool personal,
        int currentEmployeeId, CancellationToken cancellationToken = default)
    {
        if (personId <= 0 || employeeId <= 0 || currentEmployeeId <= 0) return false;
        var args = new { PersonId = personId, EmployeeId = employeeId, Personal = personal, currentEmployeeId };
        return await db.RunDbAsync(SQLQueries.UPDATE_ResponsiblePersonal, args, async connection =>
        {
            using var transaction = connection.BeginTransaction();
            try
            {
                if (!await Allowed(connection, transaction, personId, 2, cancellationToken))
                {
                    transaction.Rollback();
                    return false;
                }
                var affected = await connection.ExecuteAsync(new CommandDefinition(SQLQueries.UPDATE_ResponsiblePersonal,
                    new { PersonId = personId, EmployeeId = employeeId, Personal = personal }, transaction,
                    cancellationToken: cancellationToken));
                if (affected != 1)
                {
                    transaction.Rollback();
                    return false;
                }
                transaction.Commit();
                return true;
            }
            catch
            {
                transaction.Rollback();
                throw;
            }
        });
    }

    private static bool ValidRequest(ResponsibleMergeRequest request) =>
        request.PersonId > 0 && request.CurrentEmployeeId > 0 &&
        request.ExpectedIds.Concat(request.DesiredIds).All(id => id > 0) &&
        request.ExpectedIds.Distinct().Count() == request.ExpectedIds.Count &&
        request.DesiredIds.Distinct().Count() == request.DesiredIds.Count;

    private static async Task<ResponsibleRow[]> ReadCurrent(System.Data.Common.DbConnection connection,
        System.Data.Common.DbTransaction transaction, int personId, CancellationToken token) =>
        (await connection.QueryAsync<ResponsibleRow>(new CommandDefinition(SQLQueries.SELECT_ResponsibleWriteCurrent,
            new { PersonId = personId }, transaction, cancellationToken: token))).ToArray();

    private static async Task<bool> Allowed(System.Data.Common.DbConnection connection,
        System.Data.Common.DbTransaction transaction, int personId, int minimum, CancellationToken token)
    {
        var access = (await connection.QueryAsync<AccessRow>(new CommandDefinition(SQLQueries.SELECT_PersonAccessSnapshot,
            new { PersonId = personId, CardId = 0 }, transaction, cancellationToken: token))).SingleOrDefault();
        return access is not null && access.AccessLevel >= minimum;
    }

    private static Task Execute(System.Data.Common.DbConnection connection, System.Data.Common.DbTransaction transaction,
        string sql, object parameters, CancellationToken token) =>
        connection.ExecuteAsync(new CommandDefinition(sql, parameters, transaction, cancellationToken: token));

    private sealed class ResponsibleRow
    {
        public int EmployeeId { get; set; }
        public bool Personal { get; set; }
    }

    private sealed class AccessRow
    {
        public int AccessLevel { get; set; }
    }
}
