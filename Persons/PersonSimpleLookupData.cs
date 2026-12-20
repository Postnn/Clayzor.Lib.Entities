using System.Text.RegularExpressions;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Dapper;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Ограничения простого выбора лица из legacy PersonSimpleSelect.</summary>
public abstract record PersonSimpleLookupFilter
{
    /// <summary>Разрешённые ID.</summary>
    public IReadOnlyList<int>? Ids { get; init; }
    /// <summary>Исключённые ID.</summary>
    public IReadOnlyList<int>? NotIds { get; init; }
    /// <summary>Разрешённые типы лиц.</summary>
    public IReadOnlyList<int>? PersonTypes { get; init; }
    /// <summary>Признак государственной организации.</summary>
    public bool? IsState { get; init; }
    /// <summary>Признак проверенного лица.</summary>
    public bool? IsChecked { get; init; }
    /// <summary>Признак банка.</summary>
    public bool? IsBank { get; init; }
    /// <summary>Разрешённые ИНН.</summary>
    public IReadOnlyList<string>? Inns { get; init; }
    /// <summary>Исключённые ИНН.</summary>
    public IReadOnlyList<string>? NotInns { get; init; }
    /// <summary>Разрешённые территории.</summary>
    public IReadOnlyList<int>? TerritoryIds { get; init; }
    /// <summary>Исключённые территории.</summary>
    public IReadOnlyList<int>? NotTerritoryIds { get; init; }
    /// <summary>Разрешённые бизнес-проекты.</summary>
    public IReadOnlyList<int>? BusinessProjectIds { get; init; }
    /// <summary>Исключённые бизнес-проекты.</summary>
    public IReadOnlyList<int>? NotBusinessProjectIds { get; init; }
}

/// <summary>Читает простой справочник лиц и восстанавливает допустимые значения по ID.</summary>
public static class PersonSimpleLookupData
{
    private static readonly Regex SplitWordsPattern = new(@"[-'""\(\{\.;\!\?\:\r\n\u00A0]+",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex RemoveSpacesPattern = new(@"[ ]{2,}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Возвращает до Limit строк и ещё одну строку для определения продолжения.</summary>
    public static async Task<IReadOnlyList<PersonLookup>> SearchAsync(DbManager db,
        PersonSimpleLookupFilter? filter, string? searchText, bool startsWith, int limit,
        CancellationToken cancellationToken = default)
    {
        if (limit <= 0) throw new ArgumentOutOfRangeException(nameof(limit));
        cancellationToken.ThrowIfCancellationRequested();
        var words = SearchWords(searchText);
        var sql = SQLQueries.BuildPersonSimpleSelect(filter, words.Count, startsWith, null, out var parameters);
        for (var index = 0; index < words.Count; index++)
            parameters.Add($"SearchWord{index}", words[index]);
        parameters.Add("LimitPlusOne", checked(limit + 1));
        var rows = (await db.QueryRequiredAsync<PersonLookup>(sql, parameters, cancellationToken)).ToList();
        cancellationToken.ThrowIfCancellationRequested();
        return rows;
    }

    /// <summary>Возвращает лицо, только если его ID проходит все ограничения без текстового предиката.</summary>
    public static async Task<PersonLookup?> GetByIdAsync(DbManager db, PersonSimpleLookupFilter? filter,
        int? id, CancellationToken cancellationToken = default)
    {
        if (id is null or <= 0) return null;
        cancellationToken.ThrowIfCancellationRequested();
        var sql = SQLQueries.BuildPersonSimpleSelect(filter, 0, false, id, out var parameters);
        parameters.Add("Id", id.Value);
        var rows = await db.QueryRequiredAsync<PersonLookup>(sql, parameters, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return rows.FirstOrDefault();
    }

    internal static IReadOnlyList<string> SearchWords(string? text)
    {
        var normalized = RemoveSpacesPattern.Replace(SplitWordsPattern.Replace(text ?? "", " "), " ").Trim();
        return normalized.Length == 0 ? [] : normalized.Split(' ');
    }
}
