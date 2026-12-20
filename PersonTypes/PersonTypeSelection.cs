namespace Clayzor.Lib.Entities.PersonTypes;

/// <summary>Результат выбора типов; непустой список уточнения запрещает применение всего черновика.</summary>
public sealed record PersonTypeSelectionPlan(IReadOnlyList<AvailablePersonType> Rows,
    IReadOnlyList<int> ThemesToClarify)
{
    /// <summary>Можно применять выбор без уточнения каталогов.</summary>
    public bool CanApply => ThemesToClarify.Count == 0;
}

/// <summary>Наборные правила выбора типов без чтения состояния из DOM.</summary>
public static class PersonTypeSelection
{
    /// <summary>Раздельно обрабатывает каждую тему расширенного выбора, включая 0 и 2 типа.</summary>
    public static PersonTypeSelectionPlan FromExtended(IEnumerable<int> themeIds,
        IEnumerable<AvailablePersonType> available)
    {
        var themes = themeIds.Distinct().ToArray();
        var rows = available.ToArray();
        var automatic = new List<AvailablePersonType>();
        var clarify = new List<int>();
        foreach (var theme in themes)
        {
            var matches = rows.Where(row => row.ThemeId == theme).ToArray();
            if (matches.Length == 1) automatic.Add(matches[0]);
            else clarify.Add(theme);
        }
        return new(Sort(automatic), clarify);
    }

    /// <summary>Добавляет один автоматический тип, удаляя только связанные предки/потомки.</summary>
    public static PersonTypeSelectionPlan AddTheme(IEnumerable<AvailablePersonType> current, int themeId,
        IReadOnlyCollection<AvailablePersonType> available, IEnumerable<PersonTheme> themes)
    {
        var existing = current.ToArray();
        if (existing.Any(row => row.ThemeId == themeId) || available.Count == 0)
            return new(Sort(existing), []);
        if (available.Count != 1)
            return new(Sort(existing), [themeId]);
        var related = RelatedThemes(themes, themeId);
        return new(Sort(existing.Where(row => !related.Contains(row.ThemeId)).Concat(available)), []);
    }

    /// <summary>Подтверждает непустой допустимый набор каталогов одной темы, сохраняя соседние темы.</summary>
    public static PersonTypeSelectionPlan Confirm(IEnumerable<AvailablePersonType> current, int themeId,
        IEnumerable<int> selectedTypeIds, IEnumerable<AvailablePersonType> available)
    {
        var existing = current.ToArray();
        var options = available.Where(row => row.ThemeId == themeId).ToArray();
        var selected = selectedTypeIds.Distinct().ToArray();
        if (selected.Length == 0 || selected.Any(id => options.All(row => row.Id != id)))
            return new(Sort(existing), [themeId]);
        var chosen = options.Where(row => selected.Contains(row.Id));
        return new(Sort(existing.Where(row => row.ThemeId != themeId).Concat(chosen)), []);
    }

    /// <summary>Возвращает предков и потомков с защитой от циклических ссылок.</summary>
    public static HashSet<int> RelatedThemes(IEnumerable<PersonTheme> themes, int themeId)
    {
        var rows = themes.ToArray();
        var parents = rows.Where(row => row.Id == themeId).Select(row => row.Parent).Where(id => id.HasValue)
            .Select(id => id!.Value).ToArray();
        var result = new HashSet<int>();
        var pending = new Queue<int>(parents);
        while (pending.Count > 0)
        {
            var id = pending.Dequeue();
            if (!result.Add(id)) continue;
            foreach (var parent in rows.Where(row => row.Id == id).Select(row => row.Parent))
                if (parent.HasValue) pending.Enqueue(parent.Value);
        }
        pending = new Queue<int>(rows.Where(row => row.Parent == themeId).Select(row => row.Id));
        while (pending.Count > 0)
        {
            var id = pending.Dequeue();
            if (!result.Add(id)) continue;
            foreach (var child in rows.Where(row => row.Parent == id)) pending.Enqueue(child.Id);
        }
        return result;
    }

    private static AvailablePersonType[] Sort(IEnumerable<AvailablePersonType> rows) => rows
        .DistinctBy(row => row.Id)
        .OrderBy(row => row.ThemeName, StringComparer.OrdinalIgnoreCase)
        .ThenBy(row => row.CatalogName, StringComparer.OrdinalIgnoreCase)
        .ThenBy(row => row.Id)
        .ToArray();
}
