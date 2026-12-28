using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;

namespace Clayzor.Lib.Entities.Tree;

/// <summary>Проверенные варианты отбора в дереве мест хранения.</summary>
public enum ResidencePredicate
{
    /// <summary>Узел с дочерними элементами.</summary>
    Branch,
    /// <summary>Конечный узел.</summary>
    Leaf
}

/// <summary>Привязка согласованного кода каталога к правилу и праву сотрудника.</summary>
public sealed record ResidenceRule(int Id, ResidencePredicate Predicate, Func<Employee, bool> Allowed);

/// <summary>Метаданные доступного условия.</summary>
public sealed class ResidenceCondition
{
    /// <summary>Код условия.</summary>
    public int Id { get; init; }
    /// <summary>Тип объекта.</summary>
    public string Kind { get; init; } = "";
    /// <summary>Локализованное название.</summary>
    public string Caption { get; init; } = "";
}

/// <summary>Каталог DS_user. Непривязанные коды не участвуют в запросах.</summary>
public sealed class ResidenceConditions(DbManager users, IEnumerable<ResidenceRule> rules, Employee owner,
    Func<Task<string?>> login)
{
    /// <summary>Тип условия для справочника.</summary>
    public const string Kind = "МестаХранения";
    private readonly Dictionary<int, ResidenceRule> _rules = rules.ToDictionary(x => x.Id);

    /// <summary>Доступные подписи без текста запроса.</summary>
    public async Task<ResidenceCondition[]> ReadAsync(CancellationToken ct)
    {
        if (_rules.Count == 0) return [];
        var principal = await login();
        var actor = await Employee.GetCurrentWithRolesAsync(users, principal, ct);
        if (actor is not { Id: > 0 } || actor.Id != owner.Id) throw new UnauthorizedAccessException();
        var rows = await users.QueryRequiredAsync<ResidenceCondition>(SQLQueries.ResidenceChoices,
            new { Kind, Ids = _rules.Keys.ToArray(), Russian = actor.PrefersRussian }, ct);
        if (principal != await login()) throw new UnauthorizedAccessException();
        return rows.Where(x => x.Kind == Kind && !string.IsNullOrWhiteSpace(x.Caption)
            && _rules.TryGetValue(x.Id, out var rule) && rule.Allowed(actor)).ToArray();
    }

    /// <summary>При отзыве любого условия запрещает выполнение всего фильтра.</summary>
    public async Task<IReadOnlyDictionary<int, string>> ResolveAsync(int[] ids, CancellationToken ct)
    {
        var visible = (await ReadAsync(ct)).Select(x => x.Id).ToHashSet();
        if (ids.Any(id => !visible.Contains(id))) throw new UnauthorizedAccessException();
        return ids.Distinct().ToDictionary(id => id, id => SQLQueries.ResidenceCondition(_rules[id].Predicate));
    }
}
