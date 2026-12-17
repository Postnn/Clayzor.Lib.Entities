using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;

namespace Clayzor.Lib.Entities.PersonTypes;

/// <summary>Направление перехода после отдельной проверки права на команду.</summary>
public enum AssignmentAction
{
    /// <summary>Нет действия.</summary>
    None,
    /// <summary>Каталоги выбранной темы.</summary>
    CatalogsByTheme,
    /// <summary>Темы выбранного каталога.</summary>
    ThemesByCatalog,
    /// <summary>Одно назначение.</summary>
    Direct
}

/// <summary>Пустая ось не ограничивает выборку, ноль ищет только широкие назначения.</summary>
public sealed record AssignmentFilter(int? Employee, int? Catalog, int? Theme)
{
    /// <summary>Пустая форма не запрашивает права.</summary>
    public bool Empty => Employee == null && Catalog == null && Theme == null;

    /// <summary>Действие само по себе не предоставляет права.</summary>
    public AssignmentAction Action => Catalog > 0
        ? Employee > 0 && Theme.HasValue ? AssignmentAction.Direct : AssignmentAction.ThemesByCatalog
        : Theme > 0 ? AssignmentAction.CatalogsByTheme : AssignmentAction.None;

    /// <summary>Отбор D07 после ограничения доступа и до сортировки и подсчёта.</summary>
    public bool Matches(ThemeAssignment row)
    {
        if (Empty || Employee.HasValue && Employee != row.EmployeeId) return false;
        if (Catalog == 0 && row.CatalogId.HasValue) return false;
        if (Catalog > 0 && (row.CatalogId.HasValue ? row.CatalogId != Catalog : !row.InSelectedCatalog)) return false;
        if (Theme == null) return true;
        if (Theme == 0) return row.ThemeId == null;
        return (row.ThemeId == null || row.Ancestor) && (row.CatalogId == null || row.HasSelectedTheme);
    }

    /// <summary>Читает назначения в области исполнителя на DS_person.</summary>
    public async Task<ThemeAssignment[]> ReadAsync(DbManager persons, Inventory.Employee actor, CancellationToken token)
    {
        if (Empty || actor.Id <= 0 || Employee <= 0 || Catalog < 0 || Theme < 0) return [];
        var rows = await persons.QueryRequiredAsync<ThemeAssignment>(SQLQueries.SELECT_ThemeAssignments,
            new { Employee, Catalog, Theme, Actor = actor.Id, Russian = actor.PrefersRussian }, token);
        return rows.Where(Matches).ToArray();
    }
}

/// <summary>Реальная строка назначения, включая исходные координаты.</summary>
public sealed class ThemeAssignment
{
    /// <summary>Ключ права.</summary>
    public int Id { get; init; }
    /// <summary>Код получателя.</summary>
    public int EmployeeId { get; init; }
    /// <summary>Исходный каталог.</summary>
    public int? CatalogId { get; init; }
    /// <summary>Исходная тема.</summary>
    public int? ThemeId { get; init; }
    /// <summary>Сотрудник.</summary>
    public string? EmployeeName { get; init; }
    /// <summary>Может делегировать.</summary>
    public bool Responsible { get; init; }
    /// <summary>Разрешённая подпись каталога.</summary>
    public string? CatalogName { get; init; }
    /// <summary>Разрешённая подпись темы.</summary>
    public string? ThemeName { get; init; }
    /// <summary>Автор изменения.</summary>
    public string? Author { get; init; }
    /// <summary>Время изменения.</summary>
    public DateTime? Edited { get; init; }
    /// <summary>Тема строки есть в выбранном каталоге.</summary>
    public bool InSelectedCatalog { get; init; }
    /// <summary>Каталог строки содержит выбранную тему.</summary>
    public bool HasSelectedTheme { get; init; }
    /// <summary>Тема строки содержит выбранную по границам дерева.</summary>
    public bool Ancestor { get; init; }
    /// <summary>Скрытый каталог отличим от широкой области.</summary>
    public string Catalog => CatalogId == null ? "Все каталоги" : CatalogName ?? "Каталог недоступен";
    /// <summary>Скрытая тема отличима от широкой области.</summary>
    public string Theme => ThemeId == null ? "Все темы" : ThemeName ?? "Тема недоступна";
}
