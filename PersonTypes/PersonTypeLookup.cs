using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Entities.PersonTypes;

/// <summary>Код каталога. Ноль используется только в отдельной строке выбора «все».</summary>
public readonly record struct CatalogKey(int Value);
/// <summary>Код темы лица.</summary>
public readonly record struct ThemeKey(int Value);
/// <summary>Код доступной пары каталога и темы.</summary>
public readonly record struct PersonTypeKey(int Value);
/// <summary>Первичный ключ строки ПраваТипыЛиц.</summary>
public readonly record struct PersonTypeGrantKey(int Value);
/// <summary>Адресат назначения, не идентификатор исполнителя.</summary>
public readonly record struct ThemeRecipientKey(int Value);

/// <summary>Код и подпись текущего справочника для ClaySelect.</summary>
public sealed record PersonTypeOption
{
    /// <summary>Код в пределах выбранного справочника.</summary>
    public int Id { get; init; }
    /// <summary>Разрешённая подпись элемента.</summary>
    public string Name { get; init; } = "";
}

/// <summary>Пара, доступная сотруднику для выбора в досье.</summary>
public sealed record AvailablePersonType(int Id, int CatalogId, int ThemeId, string CatalogName, string ThemeName)
{
    /// <summary>Составной ключ для возвращаемого типа.</summary>
    public PersonTypeKey Type => new(Id);
    /// <summary>Каталог пары.</summary>
    public CatalogKey Catalog => new(CatalogId);
    /// <summary>Тема пары.</summary>
    public ThemeKey Theme => new(ThemeId);
}

/// <summary>Области выбора V3 с разными ключами и правилами поиска.</summary>
public enum PersonLookupKind
{
    /// <summary>Каталоги сотрудника.</summary>
    Catalog,
    /// <summary>Темы, в том числе с точным ограничением по каталогу.</summary>
    Theme,
    /// <summary>Коды разрешённых пар.</summary>
    Type
}

/// <summary>Общие безопасные чтения DS_person для Themes и Persons.</summary>
public sealed class PersonTypeLookup(DbManager db)
{
    /// <summary>Разбирает слова и фразы, не интерпретируя спецсимволы LIKE как маски.</summary>
    public static string[] Terms(string text)
    {
        if (text.Length > 256 || text.Any(c => char.IsControl(c) && !char.IsWhiteSpace(c)))
            throw new FormatException("Уточните поисковый запрос.");
        var words = new List<string>();
        foreach (Match match in Regex.Matches(text, @"""([^""]+)""|[\p{L}\p{Nd}/_%\[\]]+"))
        {
            var word = (match.Groups[1].Success ? match.Groups[1].Value : match.Value).Trim();
            if (word.Length > 0) words.Add(word);
        }
        if (words.Count == 0 && !string.IsNullOrWhiteSpace(text))
            throw new FormatException("Введите слово или код.");
        return words.ToArray();
    }

    /// <summary>Короткий числовой вариант дополняет поиск темы или каталога по словам.</summary>
    public static int? ShortCode(string[] terms) =>
        terms is [var word] && word.Length <= 6 && int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? id : null;

    /// <summary>Поиск и повторное разрешение ключа с одной и той же проверкой видимости.</summary>
    public async Task<PersonTypeOption[]> FindAsync(PersonLookupKind kind, CatalogKey? catalog, bool includeAll,
        string text, int? id, int take, CancellationToken token)
    {
        if (catalog is { Value: <= 0 } || take <= 0 || id < 0 || (id == 0 && !includeAll)) return [];
        var query = kind switch
        {
            PersonLookupKind.Catalog when catalog == null => SQLQueries.SELECT_PersonCatalogChoices,
            PersonLookupKind.Theme => SQLQueries.SELECT_PersonThemeChoices,
            PersonLookupKind.Type when !includeAll => SQLQueries.SELECT_PersonTypeChoices,
            _ => throw new ArgumentException("Неверная область выбора типа лица.")
        };
        var words = Terms(text);
        int? code = ShortCode(words);
        if (kind == PersonLookupKind.Type)
        {
            code = null;
            if (text.Length > 0 && text.All(char.IsAsciiDigit))
            {
                if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var typeId)) return [];
                code = typeId;
            }
        }
        var rows = await db.QueryRequiredAsync<PersonTypeOption>(query, new
        {
            Catalog = catalog?.Value, IncludeAll = includeAll, Id = id, Take = take, Code = code, Text = text,
            Words = string.Concat(words.Select(word => new XElement("w", word)))
        }, token);
        return rows.ToArray();
    }

    /// <summary>Применяет выражение ClayCompositeSqlBuilder к доступному списку до пагинации.</summary>
    public async Task<HashSet<int>> FilterKeysAsync(bool types, CatalogKey? catalog, string predicate,
        Dapper.DynamicParameters parameters, CancellationToken token)
    {
        if (types && (catalog == null || catalog.Value.Value <= 0)) return [];
        if (types) parameters.Add("Catalog", catalog!.Value.Value);
        return (await db.QueryRequiredAsync<int>(SQLQueries.PersonListKeys(types, predicate), parameters, token)).ToHashSet();
    }

    /// <summary>Подпись видимой темы. Ошибки чтения передаются вызывающему коду.</summary>
    public async Task<string> CaptionAsync(ThemeKey theme, CancellationToken token = default)
    {
        if (theme.Value <= 0) return "";
        var rows = await FindAsync(PersonLookupKind.Theme, null, false, "", theme.Value, 2, token);
        return rows.SingleOrDefault(x => x.Id == theme.Value)?.Name ?? "";
    }

    /// <summary>Все разрешённые пары конкретного каталога. Пустой каталог не расширяет поиск.</summary>
    public Task<AvailablePersonType[]> InCatalogAsync(CatalogKey catalog, CancellationToken token = default) =>
        catalog.Value > 0 ? ListAsync(catalog.Value, null, token) : Task.FromResult(Array.Empty<AvailablePersonType>());

    /// <summary>Сохраняет все варианты каталогов для каждой выбранной темы.</summary>
    public Task<AvailablePersonType[]> ByThemesAsync(IEnumerable<ThemeKey> themes, CancellationToken token = default)
    {
        var ids = themes.Select(x => x.Value).Distinct().ToArray();
        if (ids.Length == 0) return Task.FromResult(Array.Empty<AvailablePersonType>());
        if (ids.Any(id => id <= 0)) throw new FormatException("Неверный код темы лица.");
        return ListAsync(null, string.Concat(ids.Select(id => new XElement("id", id))), token);
    }

    /// <summary>Восстанавливает метаданные только видимых текущих типов; пропущенные ID не считаются удалёнными.</summary>
    public Task<AvailablePersonType[]> ByIdsAsync(IEnumerable<PersonTypeKey> types, CancellationToken token = default)
    {
        var ids = types.Select(x => x.Value).Distinct().ToArray();
        if (ids.Length == 0) return Task.FromResult(Array.Empty<AvailablePersonType>());
        if (ids.Any(id => id <= 0)) throw new FormatException("Неверный код типа лица.");
        return (ListByIdsAsync(string.Concat(ids.Select(id => new XElement("id", id))), token));
    }

    private async Task<AvailablePersonType[]> ListByIdsAsync(string ids, CancellationToken token) =>
        (await db.QueryRequiredAsync<AvailablePersonType>(SQLQueries.SELECT_PersonTypesByIds,
            new { Catalog = (int?)null, TypeIds = ids }, token)).ToArray();

    private async Task<AvailablePersonType[]> ListAsync(int? catalog, string? ids, CancellationToken token) =>
        (await db.QueryRequiredAsync<AvailablePersonType>(SQLQueries.SELECT_AvailablePersonTypes,
            new { Catalog = catalog, ThemeIds = ids }, token)).ToArray();
}
