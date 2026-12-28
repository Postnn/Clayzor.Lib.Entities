using Dapper;
using Clayzor.Lib.DALC;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Clayzor.Lib.Entities.Resources;

/// <summary>Строка дерева и результат проверки условий для собственного кода ресурса.</summary>
public sealed partial class ResourceNode
{
    /// <summary>Код ресурса.</summary>
    public int Id { get; init; }
    /// <summary>Родитель в справочнике.</summary>
    public int? Parent { get; init; }
    /// <summary>Левая граница.</summary>
    public int Left { get; init; }
    /// <summary>Правая граница.</summary>
    public int Right { get; init; }
    /// <summary>Русское название.</summary>
    public string Name { get; init; } = "";
    /// <summary>Полное число совпадений перед TOP.</summary>
    public int? Total { get; init; }
    /// <summary>Имеются непосредственные потомки.</summary>
    public bool HasChildren { get; init; }
    /// <summary>Международное название.</summary>
    public string LatinName { get; init; } = "";
    /// <summary>Найден по коду или всем словам.</summary>
    public bool TextMatch { get; init; }
    /// <summary>Входит в справочник валют.</summary>
    public bool Currency { get; init; }
    /// <summary>Количество собственных связей.</summary>
    public int TotalLinks { get; init; }
    /// <summary>Количество разных выбранных лиц, связанных непосредственно с узлом.</summary>
    public int MatchingLinks { get; init; }
}

/// <summary>Фильтр организаций. Включённый пустой список обозначает ресурсы без связей.</summary>
public sealed record ResourcePersons(bool Enabled, bool All, IReadOnlyList<int> Ids)
{
    /// <summary>Разбирает только результат старого диалога FilterOrgs.</summary>
    public static ResourcePersons Parse(string value)
    {
        var parts = value.Split('-');
        if (parts.Length != 3 || parts[1] is not ("0" or "1") || parts[2] is not ("0" or "1"))
            throw new FormatException("Некорректный фильтр организаций.");
        return new(parts[2] == "1", parts[1] == "0", parts[0] == "" ? [] : ResourceScope.Codes(parts[0]));
    }

    /// <summary>Проверяет только собственные связи ресурса.</summary>
    public bool Includes(ResourceNode node) => !Enabled || (Ids.Count == 0 ? node.TotalLinks == 0 :
        All ? node.MatchingLinks == Ids.Distinct().Count() : node.MatchingLinks > 0);
}

/// <summary>Вход одного запроса. Восстановление ветки имеет приоритет над введённым текстом.</summary>
public sealed record ResourceQuery(ResourceScope Scope, ResourcePersons Persons, string Text, bool Contains, int? Restore = null, bool HasTreeFilter = false)
{
    /// <summary>Слова и фразы V3 без обрезания после пятого слова.</summary>
    public string[] Words()
    {
        if (Restore.HasValue || string.IsNullOrWhiteSpace(Text)) return [];
        if (Text.Length > 500) throw new FormatException("Поисковый запрос длиннее 500 символов.");
        var words = Regex.Matches(Text, """(?<=")[^"]+(?=")|[/0-9А-ЯA-Z_ЁŠŽÕÄÖÜÉÀÈÙÂÊÎÔÛÇËÏŸÆæŒœßŇñ]+""",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Select(m => m.Value.Trim()).Where(x => x.Length != 0).ToArray();
        if (words.Length == 0) throw new FormatException("Введите слово или код ресурса.");
        return words;
    }

    /// <summary>Дополнительная числовая ветка поиска.</summary>
    public static int? Number(string[] words) => words.Length == 1 && Regex.IsMatch(words[0], "^[0-9]{1,6}$")
        ? int.Parse(words[0], System.Globalization.CultureInfo.InvariantCulture) : null;
}

/// <summary>Отдельные множества узлов пути и доступных для выбора совпадений.</summary>
public sealed record ResourceResult(IReadOnlyList<ResourceNode> Nodes, IReadOnlySet<int> Matches, int Count)
{
    /// <summary>Уровни до применения текста и условий панели, с сохранением ограничений вызывающей формы.</summary>
    public IReadOnlyList<ResourceNode>? Levels { get; init; }

    /// <summary>Вычисляет пересечение ограничений перед подсчётом и добавляет пути только к показанным строкам.</summary>
    public static ResourceResult Build(IReadOnlyList<ResourceNode> source, ResourceQuery query, int limit = 100)
    {
        var byId = source.ToDictionary(x => x.Id);
        var scope = query.Scope;
        if (scope.Roots.Any(root => !byId.ContainsKey(root.Id)))
            throw new FormatException("Один из корней отсутствует или недоступен.");
        bool Allowed(ResourceNode row) =>
            (scope.Roots.Count == 0 || scope.Roots.Any(root => root.Includes(byId[root.Id], row))) &&
            (scope.Ids == null || scope.Ids.Contains(row.Id)) &&
            (!scope.Currency || row.Currency) && (!scope.Unused || row.TotalLinks == 0);
        bool Included(ResourceNode row) => Allowed(row) && row.TextMatch && query.Persons.Includes(row);
        ResourceNode? restore = null;
        if (query.Restore is int selected && (!byId.TryGetValue(selected, out restore) || !Included(restore)))
            throw new FormatException("Выбранный ресурс недоступен в текущей области поиска.");

        var ordered = source.OrderBy(x => x.Left).ToArray();
        var found = ordered.Where(x => Included(x) &&
            (restore == null || x.Left >= restore.Left && x.Right <= restore.Right)).ToArray();
        var take = restore == null && (query.HasTreeFilter || !string.IsNullOrWhiteSpace(query.Text)) ? limit : found.Length;
        var matches = found.Take(take).Select(x => x.Id).ToHashSet();
        var visible = new HashSet<int>(matches);
        foreach (var id in matches)
        {
            var node = byId[id];
            while (node.Parent is int parent && byId.TryGetValue(parent, out var ancestor) &&
                ancestor.Left < node.Left && ancestor.Right > node.Right && Allowed(ancestor) && visible.Add(parent))
                node = ancestor;
        }
        return new(ordered.Where(x => visible.Contains(x.Id)).ToArray(), matches, found.Length)
        {
            Levels = query.HasTreeFilter ? ordered.Where(x => Allowed(x) &&
                (query.Persons.Includes(x) || visible.Contains(x.Id))).ToArray() : null
        };
    }
}

/// <summary>Чтение справочника без передачи данных авторизации в URL.</summary>
public static class ResourceSearch
{
    /// <summary>Ищет совпадения только в доступной области вызова.</summary>
    public static async Task<ResourceDuplicate[]> DuplicatesAsync(DbManager db, ResourceQuery query, int exclude,
        string name, string latin, CancellationToken token)
    {
        var parameters = Area(query);
        parameters.Add("Name", name);
        parameters.Add("Latin", latin);
        parameters.Add("Exclude", exclude);
        var rows = (await db.QueryRequiredAsync<ResourceDuplicate>(SQLQueries.SELECT_ResourceDuplicates, parameters, token)).ToArray();
        if (rows.Any(x => x.Id == -2)) throw new FormatException("Наименование содержит символы, которые нельзя сохранить в справочнике.");
        if (rows.Any(x => x.Id <= 0)) throw new FormatException("Один из корней отсутствует или недоступен.");
        return rows.Where(x => x.Id != exclude && x.Distance is >= 0 and < 3).ToArray();
    }

    private sealed record Setting(string Name, string? Value);

    /// <summary>Значения текущего сотрудника с переопределением по CLID.</summary>
    public static async Task<IReadOnlyDictionary<string,string>> SettingsAsync(DbManager users, int clid, CancellationToken ct)
    {
        var result = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in await users.QueryRequiredAsync<Setting>(SQLQueries.SELECT_ResourcePreferences, new { Clid = clid }, ct))
            if (row.Value != null) result[row.Name] = row.Value;
        return result;
    }

    internal static string Xml(IEnumerable<string> words) =>
        string.Concat(words.Select(w => new XElement("w", w).ToString(SaveOptions.DisableFormatting)));

    internal static DynamicParameters Area(ResourceQuery query)
    {
        var roots = query.Scope.Roots;
        var people = query.Persons.Ids.Distinct().ToArray();
        if (people.Any(id => id <= 0)) throw new FormatException("Некорректный список организаций.");
        return new DynamicParameters(new
        {
            Roots = query.Scope.RootXml,
            RootCount = roots.Count,
            People = string.Concat(people.Select(id => $"<p id='{id}'/>")),
            PersonCount = people.Length, query.Persons.Enabled, MatchAll = query.Persons.All, query.Restore
        });
    }

    private static ResourceNode[] Check(IEnumerable<ResourceNode> source)
    {
        var rows = source.ToArray();
        if (rows.Any(x => x.Id <= 0)) throw new FormatException("Один из корней отсутствует или недоступен.");
        return rows;
    }

    /// <summary>Только один уровень разрешённого дерева. Никакого текстового фильтра при ручном раскрытии.</summary>
    public static async Task<ResourceNode[]> LevelAsync(DbManager db, ResourceQuery query, int? parentId, CancellationToken ct)
    {
        var args = Area(query);
        args.Add("ParentId", parentId);
        return Check(await db.QueryRequiredAsync<ResourceNode>(SQLQueries.SELECT_ResourceLevel, args, ct));
    }

    /// <summary>Проверяет набор за одно обращение, независимо от быстрых фильтров.</summary>
    public static async Task<ResourceNode[]> ChoicesAsync(DbManager db, ResourceQuery query, int[] ids, CancellationToken ct)
    {
        if (ids.Length == 0) return [];
        if (ids.Length > 1000) throw new FormatException("Выберите не более 1000 ресурсов.");
        var args = Area(query with { Restore = null });
        args.Add("Choices", ids);
        var rows = Check(await db.QueryRequiredAsync<ResourceNode>(SQLQueries.ResourceChoicesSql, args, ct));
        if (!ids.ToHashSet().SetEquals(rows.Select(row => row.Id)))
            throw new FormatException("Часть ресурсов недоступна. Проверьте выбор.");
        return rows;
    }

    /// <summary>Проверка одной выбранной строки в исходных границах, независимо от лимита дерева.</summary>
    public static async Task<ResourceNode?> ChoiceAsync(DbManager db, ResourceQuery query, int id, CancellationToken ct)
    {
        var args = Area(query);
        args.Add("Choice", id);
        var rows = Check(await db.QueryRequiredAsync<ResourceNode>(SQLQueries.SELECT_ResourceChoice, args, ct));
        return rows is [var row] && row.Id == id && row.TextMatch ? row : null;
    }

    /// <summary>Считает в БД, передаёт не более ста совпадений и только необходимые пути.</summary>
    public static async Task<ResourceResult> ReadAsync(DbManager resources, DbManager users, ResourceQuery query, CancellationToken ct,
        Func<DynamicParameters, string?>? buildTreeFilter = null, int limit = 100)
    {
        var words = query.Words();
        var parameters = Area(query);
        parameters.Add("QuickText", query.Text);
        var normalized = words.Length == 0 ? Array.Empty<string>() :
            (await users.QueryRequiredAsync<string>(SQLQueries.SELECT_ResourceWords,
                new { Words = Xml(words) }, ct)).ToArray();
        if (normalized.Length != words.Length || normalized.Any(string.IsNullOrWhiteSpace))
            throw new FormatException("Не удалось распознать поисковое выражение.");
        ct.ThrowIfCancellationRequested();
        parameters.Add("Words", Xml(normalized));
        parameters.Add("Number", ResourceQuery.Number(words));
        parameters.Add("Limit", Math.Clamp(limit, 1, 100));
        parameters.Add("Currency", query.Scope.Currency);
        parameters.Add("Unused", query.Scope.Unused);
        parameters.Add("IdCount", query.Scope.Ids?.Count ?? 0);
        parameters.Add("Ids", query.Scope.Ids?.ToArray() ?? [-1]);
        var predicate = buildTreeFilter?.Invoke(parameters);
        if (query.HasTreeFilter && string.IsNullOrWhiteSpace(predicate) && words.Length == 0)
            throw new FormatException("Не удалось применить фильтр дерева.");
        var rows = Check(await resources.QueryRequiredAsync<ResourceNode>(SQLQueries.SELECT_ResourceMatches(predicate), parameters, ct));
        ct.ThrowIfCancellationRequested();
        if (rows.Length == 0 && query.Restore != null) throw new FormatException("Выбранный ресурс недоступен в текущей области поиска.");
        if (rows.Length == 0) return new(rows, new HashSet<int>(), 0);
        var matches = rows.Where(x => x.TextMatch).Select(x => x.Id).ToHashSet();
        return new(rows, matches, rows.Max(x => x.Total) ?? matches.Count);
    }

    /// <summary>Переподчинение или перестановка после подтверждения штатным диалогом ClayTree.</summary>
    public static async Task<string?> MoveAsync(DbManager db, int actor, ResourceNode source,
        ResourceNode target, bool reorder, CancellationToken token)
    {
        if (actor <= 0) return "Не удалось подтвердить сотрудника.";
        if (source.Parent is not > 0) return "Корневой ресурс нельзя переместить.";
        if (source.Id == target.Id || target.Left >= source.Left && target.Left <= source.Right)
            return "Нельзя переместить ресурс в собственную ветку.";
        if (reorder && source.Parent != target.Parent) return "Узлы находятся в разных группах.";
        token.ThrowIfCancellationRequested();
        var status = await db.ExecuteWriteScalarAsync<int>(SQLQueries.UPDATE_ResourcePosition, new
        {
            source.Id, Actor = actor, OldParent = source.Parent,
            ExpectedLeft = source.Left, ExpectedRight = source.Right, Target = target.Id,
            TargetLeft = target.Left, TargetRight = target.Right, Reorder = reorder
        });
        return status switch
        {
            1 => null,
            -1 => "Недостаточно прав на изменение ресурса или родителя.",
            _ => "Расположение ресурса изменилось. Обновите дерево и повторите действие."
        };
    }
}

/// <summary>Строка результата проверки дублей по ключу V3.</summary>
public sealed class ResourceDuplicate
{
    /// <summary>Код существующего ресурса.</summary>
    public int Id { get; init; }
    /// <summary>Русское название.</summary>
    public string Name { get; init; } = "";
    /// <summary>Международное название.</summary>
    public string LatinName { get; init; } = "";
    /// <summary>Расстояние Левенштейна от 0 до 2.</summary>
    public int Distance { get; init; }
}
