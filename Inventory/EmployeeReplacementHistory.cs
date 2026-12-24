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
    /// <summary>Читает оба направления одним набором; фильтрация выполняется по неизменным кодам сторон.</summary>
    public static async Task<IReadOnlyList<EmployeeReplacementHistoryItem>> ReadAsync(DbManager db,
        int employeeId, CancellationToken cancellationToken = default)
    {
        if (employeeId <= 0) return [];
        return (await db.QueryRequiredAsync<EmployeeReplacementHistoryItem>(
            SQLQueries.SELECT_EmployeeReplacementHistory, new { EmployeeId = employeeId }, cancellationToken)).ToArray();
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
