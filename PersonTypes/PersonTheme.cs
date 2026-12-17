using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Entities.PersonTypes;

/// <summary>Видимая тема лица. Код темы не является кодом пары «каталог — тема».</summary>
public sealed record PersonTheme(int Id, string Name, int? Parent, int L, int R, int CanReturn)
{
    /// <summary>Читает видимую часть дерева. Недоступный каталог не равнозначен пустому.</summary>
    public static async Task<PersonTheme[]> ReadAsync(DbManager db, int? catalogId, CancellationToken token)
    {
        if (catalogId <= 0) throw new FormatException("Неверный код каталога.");
        var args = new { CatalogId = catalogId };
        string? title = null;
        if (catalogId.HasValue)
        {
            title = (await db.QueryRequiredAsync<string>(SQLQueries.SELECT_PersonThemeCatalog, args, token)).SingleOrDefault();
            if (string.IsNullOrWhiteSpace(title)) throw new FormatException("Каталог не найден или недоступен.");
        }
        var rows = (await db.QueryRequiredAsync<PersonTheme>(SQLQueries.SELECT_PersonThemeTree, args, token)).ToArray();
        return title == null ? rows : [new(0, "КАТАЛОГ " + title, null, 0, 0, 0), .. rows];
    }
}
