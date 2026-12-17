using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.DynamicGrid;

namespace Clayzor.Lib.Entities.PersonTypes;

/// <summary>Видимая тема лица. Код темы не является кодом пары «каталог — тема».</summary>
public sealed record PersonTheme(int Id, string Name, int? Parent, int L, int R, int CanReturn)
{
    /// <summary>Состав каталога либо собственные прямые назначения авторизованного сотрудника.</summary>
    public static async Task<int[]> MarksAsync(DbManager persons, CatalogKey catalog, Inventory.Employee actor,
        bool ownAssignments, CancellationToken token)
    {
        if (actor.Id <= 0 || catalog.Value <= 0) throw new FormatException("Не определена область просмотра.");
        return (await persons.QueryRequiredAsync<int>(ownAssignments ? SQLQueries.SELECT_OwnThemeMarks :
            SQLQueries.SELECT_ThemeMembership, new { Actor = actor.Id, Catalog = catalog.Value }, token)).ToArray();
    }

    /// <summary>Читает личное раскрытие дерева, различая отсутствие и сброс.</summary>
    public static async Task<string?> ExpansionAsync(DbManager users, int client, CancellationToken token) =>
        (await users.QueryRequiredAsync<string>(SQLQueries.SELECT_ThemeExpansion, new { Client = client }, token)).SingleOrDefault();

    /// <summary>Сохраняет список раскрытых ветвей через личное представление.</summary>
    public static async Task SaveExpansionAsync(DbManager users, int client, string value, CancellationToken token)
    {
        if (client < 0 || value.Any(c => !char.IsAsciiDigit(c) && c != ','))
            throw new FormatException("Неверное состояние дерева.");
        await DynamicSql.ExecuteAsync(users, SQLQueries.INSERT_ThemeExpansion, new { Client = client, Value = value }, ct: token);
        if ((await ExpansionAsync(users, client, token))?.Trim() != value)
            throw new InvalidOperationException("Не удалось подтвердить сохранение раскрытых ветвей.");
    }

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
