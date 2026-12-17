using System.Globalization;

namespace Clayzor.Lib.Entities.Resources;

/// <summary>Ограничение по одному узлу дерева V3.</summary>
public readonly record struct ResourceRoot(int Id, int Mode)
{
    /// <summary>Принадлежность проверяется по актуальным границам дерева.</summary>
    public bool Includes(ResourceNode root, ResourceNode row) => Mode switch
    {
        2 => row.Id == Id,
        32 => row.Parent == Id,
        34 => row.Id == Id || row.Parent == Id,
        16 or 18 => row.Left >= root.Left && row.Right <= root.Right,
        _ => false
    };
}

/// <summary>Неизменяемые в окне ограничения вызывающего клиента. Пустая область и отсутствие ограничений различаются.</summary>
public sealed record ResourceScope
{
    /// <summary>Корни, объединяемые до ограничения количества строк.</summary>
    public IReadOnlyList<ResourceRoot> Roots { get; private init; } = [];
    internal string RootXml => string.Concat(Roots.Select(x => FormattableString.Invariant($"<r id='{x.Id}' mode='{x.Mode}'/>")));

    /// <summary>Допустимые коды ресурсов.</summary>
    public IReadOnlySet<int>? Ids { get; private init; }
    /// <summary>Только валюты.</summary>
    public bool Currency { get; private init; }
    /// <summary>Исключить собственные связи с лицами.</summary>
    public bool Unused { get; private init; }

    /// <summary>Строгий положительный код без знака, пробелов и переполнения.</summary>
    public static int Code(string value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0
            ? id : throw Invalid();

    private static FormatException Invalid() => new("Некорректное ограничение области поиска ресурсов.");

    /// <summary>Список кодов в URL формы, включая обрамляющие кавычки.</summary>
    public static int[] Codes(string value)
    {
        if (value.Length >= 2 && value[0] is '"' or '\'' && value[^1] == value[0]) value = value[1..^1];
        return value.Split(',').Select(x => Code(x.Trim())).Distinct().ToArray();
    }

    /// <summary>Открытие Search.aspx. ParentID относится только к созданию дочерней карточки.</summary>
    public static ResourceScope Search(string? resourceRoot, string? parent)
    {
        var roots = resourceRoot ?? parent;
        return roots == null ? new() : new() { Roots = Codes(roots).Select(x => new ResourceRoot(x, 16)).ToArray() };
    }

    /// <summary>Сокращённый V3 принимает только один код.</summary>
    public static ResourceScope ShortRoot(string value) => new() { Roots = [new(Code(value), 16)] };

    /// <summary>Вложенный searchParams после транспортного декодирования. Недопустимая опция отменяет весь запрос.</summary>
    public static ResourceScope Dso(string? parameters, bool unit = false)
    {
        if (string.IsNullOrEmpty(parameters)) throw Invalid();
        var result = new ResourceScope();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in parameters.Split('&'))
        {
            var pair = part.Split('=');
            if (pair.Length != 2 || !seen.Add(pair[0])) throw Invalid();
            var name = pair[0].ToLowerInvariant();
            if (unit)
            {
                if (name != "resource") throw Invalid();
                var raw = pair[1];
                var id = raw.EndsWith(":2;11", StringComparison.Ordinal) ? raw[..^5] : raw;
                result = result with { Ids = new HashSet<int> { Code(id) } };
                continue;
            }
            if (name is "_resourceroot" or "resourceroot")
            {
                if (result.Roots.Count != 0) throw Invalid();
                result = result with { Roots = name == "_resourceroot" ? ShortRoot(pair[1]).Roots : Search(pair[1], null).Roots };
                continue;
            }
            var parts = pair[1].Split(';');
            if (parts.Length != 2 || parts[1] is not ("1" or "3")) throw Invalid();
            if (name is "currency" or "isnotperson")
            {
                if (parts[0] != "" || parts[1] is not ("1" or "3")) throw Invalid();
                result = name == "currency" ? result with { Currency = true } : result with { Unused = true };
                continue;
            }
            if (name is not ("root" or "ids")) throw Invalid();
            var items = parts[0].Split(',').Select(item =>
            {
                var fields = item.Split(':');
                if (fields.Length != 2) throw Invalid();
                var mode = Code(fields[1]);
                if (mode is not (2 or 32 or 34 or 16 or 18) || name == "ids" && mode != 2) throw Invalid();
                return new ResourceRoot(Code(fields[0]), mode);
            }).Distinct().ToArray();
            if (name == "root" && result.Roots.Count != 0) throw Invalid();
            result = name == "root" ? result with { Roots = items } : result with { Ids = items.Select(x => x.Id).ToHashSet() };
        }
        return result;
    }
}
