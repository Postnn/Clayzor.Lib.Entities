using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Entities;

/// <summary>Снимок полномочий SQL-подключения на одну таблицу. Не заменяет права сотрудника.</summary>
public sealed class TablePermissions
{
    /// <summary>Разрешено читать таблицу.</summary>
    public bool CanSelect { get; init; }
    /// <summary>Разрешено создавать записи.</summary>
    public bool CanInsert { get; init; }
    /// <summary>Разрешено изменять записи.</summary>
    public bool CanUpdate { get; init; }
    /// <summary>Разрешено удалять записи.</summary>
    public bool CanDelete { get; init; }
    /// <summary>Чтение через явно заданный источник просмотра.</summary>
    public bool CanBrowse { get; init; }

    /// <summary>Получает все права одним запросом на подключении записи. Имена задаёт код сущности.</summary>
    public static async Task<TablePermissions> ReadAsync(DbManager db, string table, CancellationToken ct,
        string? readSource = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(table);
        var rows = await db.QueryRequiredAsync<TablePermissions>(SQLQueries.TableAccess,
            new { TableName = table, BrowseSource = readSource ?? table }, ct);
        return rows.SingleOrDefault() ?? new();
    }
}
