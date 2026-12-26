using System.Data.Common;
using Clayzor.Lib.DALC;
using Dapper;

namespace Clayzor.Lib.Entities.Locations;

/// <summary>Исходная карточка розетки для редактирования и snapshot-проверки.</summary>
public sealed class LocationSocketDetails
{
    /// <summary>Код розетки.</summary>
    public int Id { get; set; }
    /// <summary>Код расположения.</summary>
    public int LocationId { get; set; }
    /// <summary>Наименование розетки.</summary>
    public string Name { get; set; } = "";
    /// <summary>Признак работы.</summary>
    public bool IsActive { get; set; }
    /// <summary>Примечание.</summary>
    public string Notes { get; set; } = "";
    /// <summary>Код изменившего сотрудника.</summary>
    public int? ChangedBy { get; set; }
    /// <summary>Имя изменившего сотрудника.</summary>
    public string? ChangedByName { get; set; }
    /// <summary>UTC-дата изменения.</summary>
    public DateTime? ChangedAt { get; set; }
}

/// <summary>Ввод пользователя SocketForm.</summary>
public sealed class LocationSocketDraft
{
    /// <summary>Независимый снимок скалярных значений для одной операции.</summary>
    public LocationSocketDraft Snapshot() => (LocationSocketDraft)MemberwiseClone();

    /// <summary>Код розетки или 0 для новой записи.</summary>
    public int Id { get; set; }
    /// <summary>Текущее расположение.</summary>
    public int LocationId { get; set; }
    /// <summary>Необязательное новое расположение для перемещения.</summary>
    public int? MoveLocationId { get; set; }
    /// <summary>Наименование розетки.</summary>
    public string Name { get; set; } = "";
    /// <summary>Признак работы.</summary>
    public bool IsActive { get; set; } = true;
    /// <summary>Примечание.</summary>
    public string Notes { get; set; } = "";
}

/// <summary>Правила ввода розетки.</summary>
public static class LocationSocketRules
{
    /// <summary>Нормализует наименование по ограничению БД в 10 символов.</summary>
    public static string NormalizeName(string? name)
    {
        var normalized = name?.Trim() ?? string.Empty;
        if (normalized.Length == 0)
            throw new LocationRuleException("Укажите наименование розетки.");
        if (normalized.Length > 10)
            throw new LocationRuleException("Наименование розетки не должно превышать 10 символов.");
        return normalized;
    }
}

/// <summary>CRUD и атомарное перемещение розетки через legacy views.</summary>
public static class LocationSocketData
{
    /// <summary>Читает карточку розетки.</summary>
    public static async Task<LocationSocketDetails?> ReadSocketAsync(DbManager db, int id, CancellationToken ct) =>
        (await db.QueryRequiredAsync<LocationSocketDetails>(SQLQueries.SELECT_LocationSocketById, new { Id = id }, ct)).SingleOrDefault();

    /// <summary>Читает телефонные и сетевые подключения розетки.</summary>
    public static async Task<LocationSocketRow?> ReadConnectionAsync(DbManager db, int id, CancellationToken ct) =>
        (await db.QueryRequiredAsync<LocationSocketRow>(SQLQueries.SELECT_LocationSocketConnection, new { Id = id }, ct)).FirstOrDefault();

    /// <summary>Проверяет, что розетка не подключена и может быть возвращена.</summary>
    public static async Task<bool> CanChooseAsync(DbManager db, int id, CancellationToken ct) =>
        id > 0 && await db.QueryRequiredAsync<int>(SQLQueries.SELECT_LocationSocketCanChoose, new { Id = id }, ct).ContinueWith(
            result => result.Result.First() == 1, ct);

    /// <summary>Создаёт или изменяет розетку и при необходимости перемещает её в одной транзакции.</summary>
    public static async Task<int> SaveAsync(DbManager db, LocationSocketDetails? original,
        LocationSocketDraft draft, CancellationToken ct)
    {
        // Проверка назначения и MOVE должны видеть один и тот же снимок.
        draft = draft.Snapshot();
        var name = LocationSocketRules.NormalizeName(draft.Name);
        return await WriteAsync(db, async (connection, transaction, token) =>
        {
            if (original is null)
            {
                if (draft.LocationId <= 0 || await Scalar<int>(connection, transaction,
                        SQLQueries.SELECT_LocationParentExists, new { ParentId = draft.LocationId }, token) != 1)
                    throw new LocationRuleException("Расположение розетки не найдено. Обновите форму.");
            }
            if (draft.MoveLocationId is not null)
                await RequireMoveDestinationAsync(connection, transaction, draft.MoveLocationId.Value, token);

            var id = original is null
                ? await Scalar<int>(connection, transaction, SQLQueries.INSERT_LocationSocket,
                    new { draft.LocationId, Name = name, draft.IsActive, Notes = draft.Notes }, token)
                : original.Id;
            if (original is not null)
            {
                var affected = await connection.ExecuteWithSqlContextAsync(new CommandDefinition(
                    SQLQueries.UPDATE_LocationSocket, new
                    {
                        original.Id, Name = name, draft.IsActive, Notes = draft.Notes,
                        OriginalLocationId = original.LocationId, OriginalName = original.Name,
                        OriginalIsActive = original.IsActive, OriginalNotes = original.Notes,
                    }, transaction, cancellationToken: token));
                if (affected == 0)
                    throw new LocationRuleException("Розетка была изменена другим пользователем. Обновите форму.");
            }

            if (draft.MoveLocationId is not null)
                await connection.ExecuteWithSqlContextAsync(new CommandDefinition(
                    SQLQueries.MOVE_LocationSocket, new { Id = id, LocationId = draft.MoveLocationId.Value },
                    transaction, cancellationToken: token));
            return id;
        }, ct);
    }

    /// <summary>Удаляет розетку после подтверждения пользователя.</summary>
    public static Task DeleteAsync(DbManager db, int id, CancellationToken ct)
    {
        if (id <= 0)
            throw new LocationRuleException("Розетка не найдена.");
        return WriteAsync(db, async (connection, transaction, token) =>
        {
            await connection.ExecuteWithSqlContextAsync(new CommandDefinition(
                SQLQueries.DELETE_LocationSocket, new { Id = id }, transaction, cancellationToken: token));
            return id;
        }, ct);
    }

    private static async Task RequireMoveDestinationAsync(
        DbConnection connection, DbTransaction transaction, int locationId, CancellationToken ct)
    {
        if (await Scalar<int>(connection, transaction, SQLQueries.SELECT_LocationMoveDestinationAllowed,
                new { LocationId = locationId }, ct) != 1)
            throw new LocationRuleException("Новое расположение не существует, закрыто или имеет недопустимый тип.");
    }

    private static Task<T> Scalar<T>(DbConnection connection, DbTransaction transaction,
        string sql, object parameters, CancellationToken ct) =>
        connection.ExecuteScalarWithSqlContextAsync<T>(new CommandDefinition(
            sql, parameters, transaction, cancellationToken: ct))!;

    private static Task<T> WriteAsync<T>(DbManager db,
        Func<DbConnection, DbTransaction, CancellationToken, Task<T>> action, CancellationToken ct) =>
        db.RunDbAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction();
            try
            {
                var result = await action(connection, transaction, ct);
                transaction.Commit();
                return result;
            }
            catch
            {
                transaction.Rollback();
                throw;
            }
        });
}
