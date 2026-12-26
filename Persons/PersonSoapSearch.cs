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

    internal static async Task<string> SearchAsync(DbManager persons, Employee actor, string text,
        string parameters, CancellationToken token)
    {
        var values = Parse(parameters);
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

    internal static async Task<BankResult> BankAsync(DbManager persons, Employee actor, bool swift,
        string text, string parameters, CancellationToken token)
    {
        var args = Filters(actor, text, Parse(parameters));
        args.Add("Swift", swift);
        return (await persons.QueryRequiredAsync<BankResult>(SQLQueries.PersonSoapBank, args, token)).Single();
    }
}
