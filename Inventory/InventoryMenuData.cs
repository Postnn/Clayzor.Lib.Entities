using Microsoft.Data.SqlClient;
using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Entities.Inventory;

/// <summary>Read-only доступ к данным меню Inventory через существующий DbManager.</summary>
public static class InventoryMenuData
{
    /// <summary>Загружает пункты типов 1–3 и текущий запрос без чтения SQL-текста запросов.</summary>
    public static async Task<InventoryMenuLoadResult> LoadAsync(
        DbManager db, int? currentQueryId, CancellationToken cancellationToken = default)
    {
        var rows = await db.QueryRequiredAsync<object>(
            SQLQueries.SELECT_ЗапросыДляМенюИнвентаризации, null, cancellationToken);
        var items = rows.Select(row => Map((IReadOnlyDictionary<string, object?>)row)).ToList();
        var current = items.FirstOrDefault(item => item.Id == currentQueryId);

        if (current is null && currentQueryId is > 0)
        {
            try
            {
                var currentRows = await db.QueryRequiredAsync<object>(
                    SQLQueries.SELECT_ЗапросДляМенюИнвентаризации,
                    new { Id = currentQueryId.Value }, cancellationToken);
                current = currentRows.Select(row => Map((IReadOnlyDictionary<string, object?>)row)).FirstOrDefault();
            }
            catch (SqlException exception)
            {
                return new InventoryMenuLoadResult { Items = items, ContextQueryLoadError = exception };
            }
        }

        return new InventoryMenuLoadResult { Items = items, CurrentQuery = current };
    }

    /// <summary>Преобразует строку результата в типизированную модель.</summary>
    internal static InventoryMenuQuery Map(IReadOnlyDictionary<string, object?> row) => new()
    {
        Id = Convert.ToInt32(row["КодЗапроса"]),
        Caption = Text(row, "Запрос"),
        QueryType = Convert.ToInt32(row["ТипЗапроса"]),
        ListForm = Text(row, "ФормаСписка"),
        Icon = Text(row, "Пиктограмма"),
        ReportMenuItem = Text(row, "ПунктМенюОтчета"),
        ReportForm = Text(row, "ФормаОтчета"),
    };

    private static string Text(IReadOnlyDictionary<string, object?> row, string key) =>
        row.TryGetValue(key, out var value) && value is not null and not DBNull
            ? value.ToString() ?? string.Empty
            : string.Empty;
}
