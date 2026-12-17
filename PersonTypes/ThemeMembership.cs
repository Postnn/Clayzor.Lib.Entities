using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;

namespace Clayzor.Lib.Entities.PersonTypes;

/// <summary>Снимок одной пары. TypeId равен null, когда тема ещё не включена в каталог.</summary>
public sealed record ThemeMembership(int CatalogId, string Catalog, int ThemeId, string Theme, int? TypeId, bool Administered)
{
    /// <summary>Создаёт пустой снимок для поимённого заполнения полей через Dapper.</summary>
    public ThemeMembership() : this(0, "", 0, "", null, false) { }

    /// <summary>Загружает состав одной оси либо указанную пару, не включая невидимые элементы.</summary>
    public static async Task<ThemeMembership[]> ReadAsync(DbManager persons, Employee actor, int? catalog, int? theme,
        CancellationToken token)
    {
        if (actor.Id <= 0 || catalog is <= 0 || theme is <= 0 || (catalog == null && theme == null))
            throw new FormatException("Не определена область просмотра типов лиц.");
        var rows = (await persons.QueryRequiredAsync<ThemeMembership>(SQLQueries.SELECT_ThemeComposition,
            new { Catalog = catalog, Theme = theme }, token)).ToArray();
        if (rows.DistinctBy(x => (x.CatalogId, x.ThemeId)).Count() != rows.Length)
            throw new FormatException("Найдено несколько типов для одной пары каталога и темы.");
        return rows;
    }

    /// <summary>Перечитывает именно показанную пару перед запросом подтверждения.</summary>
    public async Task ValidateAsync(DbManager persons, Employee actor, CancellationToken token)
    {
        var fresh = (await ReadAsync(persons, actor, CatalogId, ThemeId, token)).SingleOrDefault();
        if (fresh != this || !Administered)
            throw new FormatException("Состав каталога или права изменились. Обновите список.");
    }

    /// <summary>Сохраняет заданное состояние без инверсии текущей отметки.</summary>
    public async Task SaveAsync(DbManager persons, Employee actor, bool include, CancellationToken token)
    {
        if (actor.Id <= 0 || !Administered || CatalogId <= 0 || ThemeId <= 0 || TypeId.HasValue == include)
            throw new FormatException("Недопустимое изменение состава каталога.");
        var result = (await persons.QueryRequiredAsync<int>(SQLQueries.SAVE_ThemeComposition, new
        {
            Actor = actor.Id, Catalog = CatalogId, Theme = ThemeId, Expected = TypeId,
            Include = include, CatalogName = Catalog, ThemeName = Theme
        }, token)).Single();
        if (result != 1)
            throw new FormatException(result switch
            {
                -1 => "Изменились права или название каталога или темы. Обновите список.",
                -2 => "Тема используется в карточках лиц этого каталога. Исключить её нельзя.",
                _ => "Состав каталога уже изменился. Обновите список."
            });
    }
}
