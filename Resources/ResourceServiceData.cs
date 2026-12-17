using System.Globalization;
using System.Xml.Linq;
using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Entities.Resources;

/// <summary>Чтение справочника и строковый XML-контракт Resources.srv без зависимости от транспорта.</summary>
public sealed class ResourceServiceData(DbManager resources, DbManager users)
{
    private sealed class ServiceRow
    {
        public int Id { get; init; }
        public string Name { get; init; } = "";
        public string LatinName { get; init; } = "";
        public int? Scale { get; init; }
        public bool IsService { get; init; }
        public int? UnitId { get; init; }
        public string? UnitName { get; init; }
        public string? SymbolRus { get; init; }
        public string? SymbolLat { get; init; }
        public int? ExtraId { get; init; }
        public int? ExtraScale { get; init; }
        public int? ExtraUnitId { get; init; }
        public string? ExtraName { get; init; }
        public string? ExtraRus { get; init; }
        public string? ExtraLat { get; init; }
        public double? Coefficient { get; init; }
        public decimal? Gross { get; init; }
        public decimal Amount { get; init; }
        public decimal Equivalent { get; init; }
    }

    private static XAttribute Attr(string key, object? value) => new(key, value ?? "");
    private static XElement Unit(int id, string? name, string? ru, string? lat) =>
        new("Unit", Attr("ID", id), Attr("Name", name), Attr("SymbolRus", ru), Attr("SymbolLat", lat));

    /// <summary>Русская подпись или #ID при отсутствии строки. Ошибка чтения не означает отсутствия.</summary>
    public async Task<string> CaptionAsync(int id, CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(id);
        var names = await resources.QueryRequiredAsync<string>(SQLQueries.SELECT_ServiceCaption, new { Id = id }, token);
        return names.SingleOrDefault() ?? "#" + id.ToString(CultureInfo.InvariantCulture);
    }

    private static async Task<ServiceRow[]> ReadRowsAsync(DbManager db, int id, CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(id);
        return (await db.QueryRequiredAsync<ServiceRow>(SQLQueries.SELECT_ServiceFullInfo,
            new { Id = id, Services = (int)КорниРесурсов.Услуги }, token)).ToArray();
    }

    /// <summary>Выбор единиц документа по тому же снимку, что и GetFullInfo.</summary>
    public static async Task<ResourceUnitSet?> ReadUnitsAsync(DbManager db, int resourceId, CancellationToken token)
    {
        var rows = await ReadRowsAsync(db, resourceId, token);
        if (rows.Length == 0) return null;
        var first = rows[0];
        var main = first.UnitId is int mainId ? new ResourceOption
            { Id = mainId, Name = first.SymbolRus ?? "", Description = first.UnitName } : null;
        var extra = rows.Where(x => x.ExtraId.HasValue).Select(x => new ResourceExtraUnit
        {
            Id = x.ExtraId!.Value, UnitId = x.ExtraUnitId ?? 0, Name = x.ExtraRus ?? "",
            Scale = x.ExtraScale, Coefficient = x.Coefficient, Gross = x.Gross, Amount = x.Amount, Equivalent = x.Equivalent
        }).ToArray();
        return new ResourceUnitSet(first.Id, main, first.Scale, extra);
    }

    /// <summary>Один ресурс и его упаковки. Код строки ExUnit и код самой единицы не взаимозаменяемы.</summary>
    public async Task<string> FullInfoAsync(int id, CancellationToken token)
    {
        var rows = await ReadRowsAsync(resources, id, token);
        if (rows.Length == 0) throw new KeyNotFoundException("Ресурс не найден.");
        var r = rows[0];
        var root = new XElement("Resource", Attr("ID", r.Id), Attr("Name", r.Name), Attr("NameLat", r.LatinName),
            Attr("Description", ""), Attr("UnitScale", r.Scale), Attr("Usluga", r.IsService.ToString()));
        if (r.UnitId is int main) root.Add(Unit(main, r.UnitName, r.SymbolRus, r.SymbolLat));
        foreach (var row in rows)
        {
            if (row.ExtraId is not int extra) continue;
            var item = new XElement("ExUnit", Attr("ID", extra), Attr("UnitScale", row.ExtraScale));
            if (row.ExtraUnitId is int unit) item.Add(Unit(unit, row.ExtraName, row.ExtraRus, row.ExtraLat));
            root.Add(item);
        }
        return root.ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>Валюты с основной единицей в порядке Nested Set.</summary>
    public async Task<string> CurrenciesAsync(CancellationToken token)
    {
        var rows = await resources.QueryRequiredAsync<ServiceRow>(SQLQueries.SELECT_ServiceCurrencies, null, token);
        return new XElement("CurrencyList", rows.Select(x => new XElement("Currency",
            Attr("ID", x.Id), Attr("Name", x.Name), Attr("Symbol", x.SymbolRus)))).ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>Параметры передаются после декодирования внешнего SOAP, эхо сохраняет исходные значения.</summary>
    public async Task<string> SearchAsync(string text, string parameters, bool units, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(parameters);
        if (parameters.Length > 8192) throw new FormatException("Слишком длинные ограничения поиска.");
        var filter = ResourceServiceFilter.Parse(parameters, units);
        var query = new ResourceQuery(filter.Scope, new(false, false, []), text, filter.Contains);
        var words = query.Words();
        var args = ResourceSearch.Area(query);
        var ids = filter.Scope.Ids;
        args.Add("IdCount", ids?.Count ?? 0);
        args.Add("Ids", ids?.ToArray() ?? [-1]);
        if (units)
        {
            args.Add("Resource", filter.Resource);
            args.Add("Words", ResourceSearch.Xml(words));
        }
        else
        {
            var normalized = words.Length == 0 ? [] :
                (await users.QueryRequiredAsync<string>(SQLQueries.SELECT_ResourceWords,
                    new { Words = ResourceSearch.Xml(words) }, token)).ToArray();
            if (normalized.Length != words.Length || normalized.Any(string.IsNullOrWhiteSpace))
                throw new FormatException("Не удалось распознать слова поиска.");
            args.Add("Words", ResourceSearch.Xml(normalized));
            args.Add("Number", ResourceQuery.Number(words));
            args.Add("Contains", query.Contains);
            args.Add("Currency", query.Scope.Currency);
            args.Add("Unused", query.Scope.Unused);
        }
        var rows = (await resources.QueryRequiredAsync<ServiceRow>(
            units ? SQLQueries.SELECT_ServiceUnits : SQLQueries.SELECT_ServiceResources, args, token)).ToArray();
        if (rows.Any(x => x.Id <= 0)) throw new FormatException("Корень недоступен.");
        return SearchResult(rows, units, text, parameters);
    }

    private static string SearchResult(ServiceRow[] rows, bool units, string text, string parameters)
    {
        var limit = units ? 50 : 12;
        var root = new XElement("SearchResult", Attr("count", Math.Min(rows.Length, limit)),
            Attr("searchText", text), Attr("searchParams", parameters), Attr("showColumnNames", "false"),
            Attr("showAdvancedSearchRow", rows.Length > limit ? "true" : "false"));
        static XElement Column(string name, string caption) => new("Column", Attr("name", name), Attr("caption", caption));
        root.Add(Column("Name", "Наименование"));
        if (units)
        {
            root.Add(Column("SymbolRus", "Обозначение русское"), Column("SymbolLat", "Обозначение международное"));
        }
        foreach (var item in rows.Take(limit))
        {
            var row = new XElement("Row", Attr("ID", item.Id), Attr("Name", item.Name));
            if (units) row.Add(Attr("SymbolRus", item.SymbolRus), Attr("SymbolLat", item.SymbolLat));
            root.Add(row);
        }
        return root.ToString(SaveOptions.DisableFormatting);
    }
}
