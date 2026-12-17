using System.Globalization;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Личные настройки поиска и досье одного сотрудника.</summary>
public sealed record PersonEditorPreferences(int PageSize, byte DateOld, bool ShowChanged,
    string SectionsJ, string SectionsN)
{
    /// <summary>Настройки поиска, загруженные из тех же параметров; запись не выполняется.</summary>
    public PersonSearchQuery Search { get; init; } = DefaultSearch;

    /// <summary>Исходные значения поиска из НастройкиПараметры.</summary>
    public static PersonSearchQuery DefaultSearch { get; } = new()
    {
        PersonType = 7, PersonCheck = 3, SubBusinessProject = true, AllBusinessProject = 0
    };

    /// <summary>Значения, совпадающие с НастройкиПараметры.</summary>
    public static PersonEditorPreferences Default { get; } = new(30, 0, false,
        "1,3,5,7,9,11,13,15,17,19,21,23,25", "2,4,6,8,10,12,14,16,18,20,22,24,30");

    /// <summary>Возвращает только изменённые разрешённые значения.</summary>
    public IReadOnlyList<PersonPreferenceWrite> Changes(PersonEditorPreferences? original)
    {
        original ??= Default;
        var changes = new List<PersonPreferenceWrite>();
        if (PageSize != original.PageSize) changes.Add(new("PersonPageSize", PageSize.ToString(CultureInfo.InvariantCulture)));
        if (DateOld != original.DateOld) changes.Add(new("PersonDateOld", DateOld.ToString(CultureInfo.InvariantCulture)));
        if (ShowChanged != original.ShowChanged) changes.Add(new("PersonChange", ShowChanged ? "1" : "0"));
        if (SectionsJ != original.SectionsJ) changes.Add(new("PersonDSectionsJ", SectionsJ));
        if (SectionsN != original.SectionsN) changes.Add(new("PersonDSectionsN", SectionsN));
        return changes;
    }

    /// <summary>Проверяет диапазоны перед сохранением или применением.</summary>
    public void Validate()
    {
        if (PageSize <= 0) throw new FormatException("Размер страницы должен быть положительным.");
        if (DateOld > 2) throw new FormatException("Неизвестный режим истории.");
    }
}

/// <summary>Одна разрешённая запись настройки.</summary>
public sealed record PersonPreferenceWrite(string Name, string Value);

/// <summary>Строка настройки из представления.</summary>
public sealed class PersonPreferenceRow
{
    /// <summary>Имя параметра.</summary>
    public string Name { get; set; } = "";
    /// <summary>Значение параметра.</summary>
    public string Value { get; set; } = "";
}

/// <summary>Разбор только известных настроек Persons.</summary>
public static class PersonPreferenceReader
{
    /// <summary>Применяет значения CLID к значениям по умолчанию; внешние ограничения игнорируются.</summary>
    public static PersonEditorPreferences Read(IEnumerable<PersonPreferenceRow> rows)
    {
        var values = rows.GroupBy(row => row.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Last().Value, StringComparer.OrdinalIgnoreCase);
        string Get(string name, string fallback) => values.GetValueOrDefault(name) ?? fallback;
        var pageSize = int.TryParse(Get("PersonPageSize", "30"), NumberStyles.None, CultureInfo.InvariantCulture, out var page)
            ? page : 0;
        var dateOld = byte.TryParse(Get("PersonDateOld", "0"), NumberStyles.None, CultureInfo.InvariantCulture, out var old)
            ? old : byte.MaxValue;
        var result = new PersonEditorPreferences(pageSize, dateOld,
            Get("PersonChange", "0") == "1", Get("PersonDSectionsJ", Default.SectionsJ),
            Get("PersonDSectionsN", Default.SectionsN))
        {
            Search = DefaultSearch with
            {
                WhereSearch = Int(values, "PersonWhereSearch", 1),
                HowSearch = Int(values, "PersonHowSearch", 1),
                PersonType = Int(values, "PersonType", 7),
                PersonCheck = Int(values, "PersonCheck", 3),
                LegalForm = OptionalInt(values, "PersonOPForma"),
                SubThemes = Int(values, "PersonSubThemes", 0) == 1,
                BusinessProject = OptionalInt(values, "PersonBProject"),
                SubBusinessProject = Int(values, "PersonSubBProject", 1) == 1,
                AllBusinessProject = OptionalInt(values, "PersonAllBProject") ?? 0,
                ResponsibleEmployees = Ids(values, "PersonUsers"),
                Themes = Ids(values, "PersonThemes"),
                CustomsUnion = OptionalInt(values, "PersonTUnion"),
                Link = OptionalInt(values, "PersonLink"),
                LinkType = OptionalInt(values, "PersonLinkType"),
                ForSend = OptionalInt(values, "PersonForSend"),
                AdvancedSearch = OptionalInt(values, "PersonAdvSearch"),
                Area = OptionalInt(values, "PersonArea"),
                ValidAt = PersonSearchQuery.ParseDate(Get("PersonValidAt", "")),
                Employee = OptionalInt(values, "PersonEmployee")
            }
        };
        result.Validate();
        result.Search.ToParameters();
        return result;
    }

    private static int Int(IReadOnlyDictionary<string, string> values, string name, int fallback)
    {
        var text = values.GetValueOrDefault(name);
        if (string.IsNullOrWhiteSpace(text)) text = fallback.ToString(CultureInfo.InvariantCulture);
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : throw new FormatException($"Неверная настройка {name}.");
    }

    private static int? OptionalInt(IReadOnlyDictionary<string, string> values, string name) =>
        values.GetValueOrDefault(name) is { Length: > 0 } text
            ? int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                ? value : throw new FormatException($"Неверная настройка {name}.")
            : null;

    private static IReadOnlyList<int>? Ids(IReadOnlyDictionary<string, string> values, string name)
    {
        if (!values.TryGetValue(name, out var text) || text.Length == 0) return null;
        if (string.IsNullOrWhiteSpace(text)) return [];
        return text.Split(',', StringSplitOptions.TrimEntries).Select(id =>
            int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0
                ? value : throw new FormatException($"Неверная настройка {name}.")).Distinct().ToArray();
    }

    private static PersonEditorPreferences Default => PersonEditorPreferences.Default;
    private static PersonSearchQuery DefaultSearch => PersonEditorPreferences.DefaultSearch;
}
