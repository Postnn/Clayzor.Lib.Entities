namespace Clayzor.Lib.Entities.Resources;

/// <summary>Адаптер Search и SearchUnit: транспорт уже декодировал два строковых аргумента.</summary>
public sealed record ResourceServiceFilter(ResourceScope Scope, int? Resource, bool Contains)
{
    /// <summary>Разбирает только известные фильтры. Неизвестный или пустой фильтр не снимает ограничение.</summary>
    public static ResourceServiceFilter Parse(string parameters, bool units)
    {
        if (parameters.Length == 0) return new(new(), null, false);
        var parts = new List<string>();
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int? resource = null;
        var contains = false;
        foreach (var raw in parameters.TrimStart('?', '&').Split('&'))
        {
            var pair = raw.Split('=');
            if (pair.Length != 2 || !keys.Add(pair[0])) throw new FormatException("Некорректные параметры поиска.");
            var key = pair[0].ToLowerInvariant();
            var value = pair[1];
            if (key == "search")
            {
                // V3 заменяет текст из FOpt отдельным аргументом searchText.
                var flags = value.Split(';');
                if (flags.Length != 2 || flags[1] is not ("1" or "3" or "49" or "51" or "65" or "67"))
                    throw new FormatException("Неизвестный режим поиска.");
                contains = !units && flags[1] is "65" or "67";
                continue;
            }
            if (units && key == "resource")
            {
                if (value.EndsWith(":2;1", StringComparison.Ordinal) || value.EndsWith(":2;3", StringComparison.Ordinal))
                    value = value[..^4] + ":2;11";
                resource = ResourceScope.Dso("resource=" + value, true).Ids!.Single();
                continue;
            }
            if (units && key != "id") throw new FormatException("Неизвестное ограничение единиц.");
            if (units) key = "ids";
            if (key == "ids" && (value.EndsWith(";9", StringComparison.Ordinal) || value.EndsWith(";11", StringComparison.Ordinal)))
                value = value[..value.LastIndexOf(';')] + ";3";
            parts.Add(key + "=" + value);
        }
        var scope = parts.Count == 0 ? new ResourceScope() : ResourceScope.Dso(string.Join('&', parts));
        if (scope.Ids?.Count > 2000) throw new FormatException("Слишком много кодов.");
        return new(scope, resource, contains);
    }
}
