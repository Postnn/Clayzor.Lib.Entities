using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Entities.Inventory;

/// <summary>Строка истории замещения с однозначными кодами обеих сторон.</summary>
public sealed record EmployeeReplacementHistoryItem
{
    /// <summary>Код замещения.</summary>
    public int Id { get; init; }
    /// <summary>Код замещаемого.</summary>
    public int EmployeeId { get; init; }
    /// <summary>Имя замещаемого.</summary>
    public string EmployeeName { get; init; } = "";
    /// <summary>Код замещающего.</summary>
    public int DeputyId { get; init; }
    /// <summary>Имя замещающего.</summary>
    public string DeputyName { get; init; } = "";
    /// <summary>Первый день отсутствия.</summary>
    public DateTime StartDate { get; init; }
    /// <summary>День выхода.</summary>
    public DateTime ReturnDate { get; init; }
    /// <summary>Примечание.</summary>
    public string Notes { get; init; } = "";
    /// <summary>Версия строки.</summary>
    public DateTime? ChangedAt { get; init; }
}

/// <summary>Разделяет историю «кого замещает» и «кто замещает» без команды завершения.</summary>
public static class EmployeeReplacementHistory
{
    /// <summary>Читает оба направления одним набором, ограниченным доступом текущего SQL principal.</summary>
    public static Task<IReadOnlyList<EmployeeReplacementHistoryItem>> ReadAsync(DbManager db,
        int employeeId, CancellationToken cancellationToken = default) =>
        ReadCoreAsync(db, employeeId, null, null, cancellationToken);

    /// <summary>Проверяет свежего сотрудника по principal, совпадение ActorId и доступ к целевому сотруднику.</summary>
    public static async Task<bool> HasAccessAsync(DbManager db, string? windowsPrincipal, int actorId,
        int employeeId, CancellationToken cancellationToken = default)
    {
        if (actorId <= 0 || employeeId <= 0 || string.IsNullOrWhiteSpace(windowsPrincipal)) return false;
        var employee = await Employee.GetCurrentAsync(db, windowsPrincipal, cancellationToken);
        if (employee is not { Id: > 0 } || employee.Id != actorId) return false;
        return await HasAccessAsync(db, windowsPrincipal, actorId, employeeId, true, cancellationToken);
    }

    /// <summary>Проверяет доступ без повторного разрешения уже подтверждённого ActorId по SQL principal.</summary>
    public static async Task<bool> HasAccessAsync(DbManager db, string? windowsPrincipal, int actorId,
        int employeeId, bool actorConfirmed, CancellationToken cancellationToken = default)
    {
        if (!actorConfirmed || actorId <= 0 || employeeId <= 0 || string.IsNullOrWhiteSpace(windowsPrincipal)) return false;
        return (await db.QueryRequiredAsync<int>(SQLQueries.SELECT_EmployeeReplacementAccess,
            new { EmployeeId = employeeId, ActorId = actorId, Login = windowsPrincipal }, cancellationToken)).FirstOrDefault() == 1;
    }

    /// <summary>Читает историю с примечаниями только после свежего подтверждения права; при отказе не выполняет чтение.</summary>
    public static async Task<IReadOnlyList<EmployeeReplacementHistoryItem>> ReadAuthorizedAsync(DbManager db,
        string? windowsPrincipal, int actorId, int employeeId, CancellationToken cancellationToken = default)
    {
        if (!await HasAccessAsync(db, windowsPrincipal, actorId, employeeId, true, cancellationToken)) return [];
        return await ReadCoreAsync(db, employeeId, actorId, windowsPrincipal, cancellationToken);
    }

    private static async Task<IReadOnlyList<EmployeeReplacementHistoryItem>> ReadCoreAsync(DbManager db,
        int employeeId, int? actorId, string? windowsPrincipal, CancellationToken cancellationToken)
    {
        if (employeeId <= 0) return [];
        return (await db.QueryRequiredAsync<EmployeeReplacementHistoryItem>(
            SQLQueries.SELECT_EmployeeReplacementHistory,
            new { EmployeeId = employeeId, ActorId = actorId, Login = windowsPrincipal }, cancellationToken)).ToArray();
    }

    /// <summary>Замещения, в которых сотрудник является замещаемым.</summary>
    public static IReadOnlyList<EmployeeReplacementHistoryItem> ReplacedByOthers(
        IEnumerable<EmployeeReplacementHistoryItem> rows, int employeeId) =>
        rows.Where(row => row.EmployeeId == employeeId).ToArray();

    /// <summary>Замещения, в которых сотрудник исполняет обязанности другого.</summary>
    public static IReadOnlyList<EmployeeReplacementHistoryItem> ReplacesOthers(
        IEnumerable<EmployeeReplacementHistoryItem> rows, int employeeId) =>
        rows.Where(row => row.DeputyId == employeeId).ToArray();
}
