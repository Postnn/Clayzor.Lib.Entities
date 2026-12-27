using System.Globalization;
using System.Xml.Linq;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Чтение для srv.asmx независимо от настроек подсказки и страниц грида.</summary>
internal static class PersonSoapSearch
{
    internal static Dictionary<string, string> Parse(string? parameters)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in (parameters ?? "").Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = part.Split('=', 2);
            if (pair.Length != 2 || !result.TryAdd(pair[0], pair[1]))
                throw new FormatException("Неоднозначный параметр поиска.");
        }
        return result;
    }

    private static int Number(string value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
            ? n : throw new FormatException("Ожидается числовой код.");

    internal static int[] Ids(string? input)
    {
        if (string.IsNullOrEmpty(input)) return [];
        var ids = input.Split(',').Select(Number).Distinct().ToArray();
        if (ids.Length > 2000) throw new FormatException("Слишком много кодов для одного запроса.");
        return ids;
    }

    private static int? Optional(Dictionary<string, string> values, string name) =>
        values.GetValueOrDefault(name) is { Length: > 0 } value ? Number(value) : null;

    private static Dapper.DynamicParameters Filters(Employee actor, string text, Dictionary<string, string> values)
    {
        if (actor.Id <= 0) throw new UnauthorizedAccessException();
        int? kind = values.GetValueOrDefault("persontype") switch { null or "" => null, "2" => 2, _ => 1 };
        int? verified = values.GetValueOrDefault("personcheck") switch { null or "" => null, "1" => 1, _ => 0 };
        return new Dapper.DynamicParameters(new
        {
            Actor = actor.Id, Text = text, Kind = kind, Verified = verified,
            Project = values.GetValueOrDefault("personallbproject") == "1",
            Excluded = Optional(values, "personexcept")
        });
    }

    internal static Task<string> SearchAsync(DbManager persons, Employee actor, string text,
        string parameters, CancellationToken token) =>
        SearchAsync(persons, actor, text, Parse(parameters), token);

    internal static async Task<string> SearchAsync(DbManager persons, Employee actor, string text,
        Dictionary<string, string> values, CancellationToken token)
    {
        text = text.Trim();
        var numeric = text.Length > 0 && text.All(char.IsAsciiDigit);
        var args = Filters(actor, !numeric && text.Length > 50 ? text[..50] : text, values);
        var link = Optional(values, "personlink");
        var type = link.HasValue ? Optional(values, "personlinktype") : null;
        var limit = Ids(values.GetValueOrDefault("idlimit"));
        var recommended = limit.Length == 0 ? Ids(values.GetValueOrDefault("idrecommended")) : [];
        DateTime? day = null;
        if (values.GetValueOrDefault("personvalidat") is { Length: > 0 } date && date != "0")
            day = DateTime.ParseExact(date, ["yyyyMMdd", "yyyy-MM-dd", "dd.MM.yyyy"],
                CultureInfo.InvariantCulture, DateTimeStyles.None);
        args.Add("Numeric", numeric);
        args.Add("Code", numeric && text.Length <= 9 ? Number(text) : (int?)null, System.Data.DbType.Int32);
        args.Add("Link", link, System.Data.DbType.Int32);
        args.Add("Relation", type.HasValue ? Math.Max(1, type.Value / 10) : (int?)null, System.Data.DbType.Int32);
        args.Add("Direction", !type.HasValue ? 0 : type.Value % 2 == 1 ? 1 : 2);
        args.Add("Area", Optional(values, "personarea"), System.Data.DbType.Int32);
        args.Add("UnionOnly", values.GetValueOrDefault("persontunion") is not (null or "0"));
        args.Add("ValidAt", day, System.Data.DbType.Date);

        async Task<PersonSearchRow[]> Read(int[] ids)
        {
            var query = new Dapper.DynamicParameters(args);
            query.Add("Limited", ids.Length != 0);
            query.Add("Ids", ids);
            query.Add("Take", limit.Length > 0 ? limit.Length : 13);
            return (await persons.QueryRequiredAsync<PersonSearchRow>(SQLQueries.PersonSoapSearch, query, token)).ToArray();
        }

        var rows = await Read(limit.Length > 0 ? limit : recommended);
        var advanced = limit.Length > 0 ? rows.Length == 0 : rows.Length > 12;
        if (recommended.Length > 0 && rows.Length != 1)
        {
            var all = await Read([]);
            advanced = rows.Length > 12 || rows.Length != all.Length;
            if (rows.Length == 0) rows = all;
        }
        token.ThrowIfCancellationRequested();
        var root = new XElement("SearchResult", new XAttribute("showColumnNames", true));
        if (limit.Length == 0 && values.GetValueOrDefault("footer") is { Length: > 0 } footer)
            root.SetAttributeValue("advancedSearchRowCaption", footer);
        if (values.GetValueOrDefault("header") is { Length: > 0 } header) root.SetAttributeValue("caption", header);
        root.SetAttributeValue("showAdvancedSearchRow", advanced);
        root.Add(new XElement("Column", new XAttribute("name", "Name"), new XAttribute("caption", "Название")),
            new XElement("Column", new XAttribute("name", "INN"), new XAttribute("caption", "ИНН"), new XAttribute("width", "50%")));
        if (limit.Length > 0 || rows.Length <= 12)
            foreach (var item in rows)
                root.Add(new XElement("Row", new XAttribute("ID", item.Id), new XAttribute("Name", item.Name ?? ""),
                    new XAttribute("INN", item.Inn ?? "")));
        return root.ToString(SaveOptions.DisableFormatting);
    }

    internal sealed class BankResult
    {
        /// <summary>Число совпадений без ограничения подсказки.</summary>
        public int Matches { get; set; }
        /// <summary>Единственный банк либо ноль.</summary>
        public int Id { get; set; }
    }

    internal static Task<BankResult> BankAsync(DbManager persons, Employee actor, bool swift,
        string text, string parameters, CancellationToken token) =>
        BankAsync(persons, actor, swift, text, Parse(parameters), token);

    internal static async Task<BankResult> BankAsync(DbManager persons, Employee actor, bool swift,
        string text, Dictionary<string, string> values, CancellationToken token)
    {
        var args = Filters(actor, text, values);
        args.Add("Swift", swift);
        return (await persons.QueryRequiredAsync<BankResult>(SQLQueries.PersonSoapBank, args, token)).Single();
    }

    private sealed class RailRow
    {
        /// <summary>Код МПС.</summary>
        public int Code { get; set; }
        /// <summary>Название станции.</summary>
        public string Station { get; set; } = "";
        /// <summary>Железная дорога.</summary>
        public string Road { get; set; } = "";
    }

    internal static Task<string> RailAsync(DbManager persons, Employee actor, string text,
        string parameters, CancellationToken token) =>
        RailAsync(persons, actor, text, Parse(parameters), token);

    internal static async Task<string> RailAsync(DbManager persons, Employee actor, string text,
        Dictionary<string, string> values, CancellationToken token)
    {
        if (actor.Id <= 0) throw new UnauthorizedAccessException();
        text = text.Trim();
        int? code = text.Any(char.IsAsciiDigit) ? Number(text) : null;
        var road = values.GetValueOrDefault("rwstationroad") is null or "" or "-1"
            ? -1 : Number(values["rwstationroad"]);
        var limit = Ids(values.GetValueOrDefault("idlimit"));
        var recommended = limit.Length == 0 ? Ids(values.GetValueOrDefault("idrecommended")) : [];
        var ids = limit.Length > 0 ? limit : recommended;
        async Task<RailRow[]> Read(bool fallback)
        {
            var args = new
            {
                Actor = actor.Id, Text = text, RailWay = road, Code = code, Fallback = fallback,
                Limited = ids.Length > 0, Ids = ids, Take = fallback ? ids.Length : 50
            };
            return (await persons.QueryRequiredAsync<RailRow>(SQLQueries.PersonSoapRail, args, token)).ToArray();
        }

        var rows = await Read(false);
        var advanced = limit.Length > 0 && rows.Length == 0;
        if (recommended.Length > 0 && rows.Length != 1)
        {
            var reserve = await Read(true);
            advanced = rows.Length != reserve.Length;
            if (rows.Length == 0) rows = reserve;
        }
        token.ThrowIfCancellationRequested();
        var root = new XElement("SearchResult", new XAttribute("showColumnNames", true));
        if (limit.Length == 0 && values.GetValueOrDefault("footer") is { Length: > 0 } footer)
            root.SetAttributeValue("advancedSearchRowCaption", footer);
        if (values.GetValueOrDefault("header") is { Length: > 0 } header) root.SetAttributeValue("caption", header);
        root.SetAttributeValue("showAdvancedSearchRow", advanced);
        void Column(string name, string caption, string width) => root.Add(new XElement("Column",
            new XAttribute("name", name), new XAttribute("caption", caption), new XAttribute("width", width)));
        Column("KodMps", "КодМПС", "15px");
        Column("StantsiyaZhD", "СтанцияЖД", "235px");
        Column("ZheleznayaDoroga", "ЖелезнаяДорога", "150px");
        foreach (var row in rows)
            root.Add(new XElement("Row", new XAttribute("ID", row.Code), new XAttribute("KodMps", row.Code),
                new XAttribute("StantsiyaZhD", row.Station), new XAttribute("ZheleznayaDoroga", row.Road)));
        return root.ToString(SaveOptions.DisableFormatting);
    }
}
