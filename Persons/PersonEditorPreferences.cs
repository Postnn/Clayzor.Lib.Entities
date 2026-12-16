using System.Globalization;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Личные настройки поиска и досье одного сотрудника.</summary>
public sealed record PersonEditorPreferences(int PageSize, byte DateOld, bool ShowChanged,
    string SectionsJ, string SectionsN)
{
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
            Get("PersonDSectionsN", Default.SectionsN));
        result.Validate();
        return result;
    }

    private static PersonEditorPreferences Default => PersonEditorPreferences.Default;
}
