using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;

namespace Clayzor.Lib.Entities.Stores;

/// <summary>Проверенные варианты отбора. Код каталога не является кодом предиката.</summary>
public enum StoreQueryPredicate
{
    /// <summary>Указан непустой IBAN.</summary>
    HasIban,
    /// <summary>Задано место хранения.</summary>
    HasStorage
}

/// <summary>Серверное сопоставление проверенного ID с реализацией и правилом доступа.</summary>
public sealed record StoreQueryRule(int Id, StoreQueryPredicate Predicate, Func<Employee,bool> Allowed);

/// <summary>Публичная часть дополнительного условия.</summary>
public sealed record StoreQueryChoice(int Id, string Caption);

/// <summary>Читает только метаданные DS_user. Пустая карта не разрешает ни одного условия.</summary>
public sealed class StoreQueryCatalog(DbManager users, IEnumerable<StoreQueryRule> rules, Func<Task<string>> login)
{
    private readonly Dictionary<int,StoreQueryRule> _rules = rules.ToDictionary(x=>x.Id);
    private sealed class Item
    {
        public int Id { get; set; }
        public string? Kind { get; set; }
        public string? Caption { get; set; }
    }

    /// <summary>Есть хотя бы одно утверждённое серверное сопоставление.</summary>
    public bool Configured => _rules.Count != 0;

    /// <summary>Выбор по типу и текущим правам. Возвращает только ID и локализованную подпись.</summary>
    public async Task<StoreQueryChoice[]> ChoicesAsync(Employee actor,CancellationToken token)
    {
        if (!Configured) throw Unavailable();
        return await ReadAsync(actor,_rules.Keys.ToArray(),token);
    }

    internal static FormatException Unavailable() =>
        new("Дополнительное условие склада недоступно. Поиск без него не выполняется.");

    internal async Task<StoreQueryPredicate[]> ResolveAsync(Employee actor,int[] selected,CancellationToken token)
    {
        if (selected.Length is 0 or >500) throw Unavailable();
        var ids=selected.Distinct().ToArray();
        if (ids.Any(id=>id<=0 || !_rules.ContainsKey(id))) throw Unavailable();
        var permitted=await ReadAsync(actor,ids,token);
        if (!ids.ToHashSet().SetEquals(permitted.Select(x=>x.Id))) throw Unavailable();
        return ids.Select(id=>_rules[id].Predicate).Distinct().ToArray();
    }

    /// <summary>Перепроверяет доступ к каждому листу перед построением запроса грида.</summary>
    public async Task<IReadOnlyDictionary<int,string>> ResolveGridAsync(Employee actor,int[] ids,CancellationToken token)
    {
        await ResolveAsync(actor,ids,token);
        return ids.Distinct().ToDictionary(id=>id,id=>SQLQueries.StoreCondition(_rules[id].Predicate, true));
    }

    private async Task<StoreQueryChoice[]> ReadAsync(Employee actor,int[] ids,CancellationToken token)
    {
        const string kind="Склады";
        token.ThrowIfCancellationRequested();
        var principal=await login();
        var current=await Employee.GetCurrentWithRolesAsync(users,principal,token);
        if (current is not { Id:>0 } || current.Id!=actor.Id)
            throw new UnauthorizedAccessException("Не подтверждён сотрудник для проверки условий склада.");
        var rows=await users.QueryRequiredAsync<Item>(SQLQueries.SELECT_StoreQueryChoices,
            new { Kind=kind,Ids=ids,Russian=current.PrefersRussian },token);
        token.ThrowIfCancellationRequested();
        if (!string.Equals(principal,await login(),StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("Изменился сотрудник.");
        var requested=ids.ToHashSet();
        return rows.Where(x=>x.Kind==kind && !string.IsNullOrWhiteSpace(x.Caption) && requested.Contains(x.Id)
                && _rules.TryGetValue(x.Id,out var rule) && rule.Allowed(current))
            .Select(x=>new StoreQueryChoice(x.Id,x.Caption!)).ToArray();
    }
}
