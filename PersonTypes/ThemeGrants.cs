using System.Globalization;
using System.Xml.Linq;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;

namespace Clayzor.Lib.Entities.PersonTypes;

/// <summary>Координаты прямой строки. Ноль обозначает все значения соответствующей оси.</summary>
public readonly record struct GrantScope(int Catalog, int Theme)
{
    /// <summary>Исходная область строки, включая широкие назначения.</summary>
    public static GrantScope From(ThemeAssignment row) => new(row.CatalogId ?? 0,row.ThemeId ?? 0);
}

/// <summary>Серверный снимок одного получателя. В браузер передаются только доступные варианты.</summary>
public sealed class ThemeGrants
{
    private sealed class Direct
    {
        /// <summary>Код прямого права.</summary>
        public int Id { get; init; }
        /// <summary>Код каталога или ноль.</summary>
        public int Catalog { get; init; }
        /// <summary>Код темы или ноль.</summary>
        public int Theme { get; init; }
        /// <summary>Признак делегирования.</summary>
        public int Flag { get; init; }
        /// <summary>Код автора.</summary>
        public int Editor { get; init; }
        /// <summary>Версия строки.</summary>
        public DateTime Stamp { get; init; }
    }

    private readonly Dictionary<GrantScope, Direct> _before;
    private readonly HashSet<GrantScope> _allowed;
    private readonly int _actor;
    private readonly int _target;
    private bool _submitted;

    private ThemeGrants(int actor, int target, HashSet<GrantScope> allowed, IEnumerable<Direct> rows)
    {
        _actor = actor;
        _target = target;
        _allowed = allowed;
        _before = new();
        foreach (var row in rows)
            if (row.Id <= 0 || row.Flag is not (0 or 1) || !_before.TryAdd(new(row.Catalog,row.Theme), row))
                throw new FormatException("Неоднозначные права сотрудника. Обновите список.");
    }

    /// <summary>Вычисляет доступные для изменения пары и широкие области отдельно.</summary>
    public static async Task<HashSet<GrantScope>> AllowedAsync(DbManager persons, Employee actor, CancellationToken token)
    {
        if (actor.Id <= 0) return [];
        var items = await persons.QueryRequiredAsync<(int Catalog,int Theme)>(SQLQueries.SELECT_ManageableThemeScopes,
            new { Actor = actor.Id }, token);
        return items.Select(x => new GrantScope(x.Catalog,x.Theme)).ToHashSet();
    }

    /// <summary>Отдельно проверяет полномочие передать право делегирования получателю.</summary>
    public static async Task<bool> CanDelegateAsync(DbManager persons, Employee actor, GrantScope scope, CancellationToken token)
    {
        if (actor.Id <= 0 || scope == default || scope.Catalog < 0 || scope.Theme < 0) return false;
        return (await persons.QueryRequiredAsync<bool>(SQLQueries.SELECT_CanDelegateTheme,
            new { Actor = actor.Id, scope.Catalog, scope.Theme }, token)).Single();
    }

    /// <summary>Снимок на начало редактирования, отдельный для каждого сотрудника.</summary>
    public static async Task<ThemeGrants> LoadAsync(DbManager persons, Employee actor, int target, CancellationToken token)
    {
        if (target <= 0 || actor.Id <= 0 || target == actor.Id)
            throw new FormatException("Выберите другого сотрудника. Собственные права менять нельзя.");
        var allowed = await AllowedAsync(persons, actor, token);
        if (allowed.Count == 0) throw new FormatException("Нет полномочий для назначения прав.");
        var rows = await persons.QueryRequiredAsync<Direct>(SQLQueries.SELECT_ThemeGrantSnapshot, new { Target = target }, token);
        return new(actor.Id, target, allowed, rows);
    }

    /// <summary>Возвращает только прямые назначения на доступной части выбранной оси.</summary>
    public HashSet<int> Initial(bool byTheme, int fixedId) => _before.Keys
        .Where(x => _allowed.Contains(x) && (byTheme ? x.Theme : x.Catalog) == fixedId)
        .Select(x => byTheme ? x.Catalog : x.Theme).ToHashSet();

    /// <summary>Допустимо ли изменение именно этой области.</summary>
    public bool CanEdit(GrantScope key) => _allowed.Contains(key);

    /// <summary>Проверяет идентичность строки на момент открытия подтверждения.</summary>
    public void Verify(ThemeAssignment row)
    {
        if (row.EmployeeId != _target || !_before.TryGetValue(GrantScope.From(row),out var saved) ||
            saved.Id != row.Id || saved.Stamp != row.Edited || saved.Flag != (row.Responsible ? 1 : 0))
            throw new FormatException("Назначение изменилось. Обновите список.");
    }

    /// <summary>Применяет точечное изменение или разность наборов. null снимает право.</summary>
    public async Task SaveAsync(DbManager persons, DbManager users, IReadOnlyDictionary<GrantScope,bool?> changes,
        CancellationToken token)
    {
        if (_submitted) throw new FormatException("Перед повтором перечитайте права.");
        var diff = new Dictionary<GrantScope,int>();
        foreach (var (key, value) in changes)
        {
            if (!_allowed.Contains(key) || key == default) throw new FormatException("Нет полномочий на выбранную область.");
            var flag = value == null ? -1 : value.Value ? 1 : 0;
            if ((_before.GetValueOrDefault(key)?.Flag ?? -1) != flag) diff.Add(key, flag);
        }
        if (diff.Count == 0) return;
        var final = _before.Keys.Where(x => diff.GetValueOrDefault(x) != -1).Union(diff.Keys.Where(x => diff[x]>=0)).ToArray();
        foreach (var added in final.Where(x => !_before.ContainsKey(x)))
            if (final.Any(x => added != x && (added.Catalog == x.Catalog || added.Catalog == 0 || x.Catalog == 0)
                && (added.Theme == x.Theme || added.Theme == 0 || x.Theme == 0)))
                throw new FormatException("Область пересекается с другим назначением. Проверьте широкие права сотрудника.");
        if (diff.Any(x => x.Value >= 0))
        {
            var staff = await ThemeEmployees.FindAsync(users,false,"",new(_target),2,token);
            if (staff is not [var person] || person.Id != _target || person.EmploymentStatus != 0)
                throw new FormatException("Для назначения требуется работающий сотрудник с действующей учётной записью.");
        }
        var xml = new XElement("grants",
            _before.Values.Select(x => new XElement("old",new XAttribute("id",x.Id),new XAttribute("c",x.Catalog),
                new XAttribute("t",x.Theme),new XAttribute("f",x.Flag),new XAttribute("e",x.Editor),
                new XAttribute("s",x.Stamp.ToString("yyyy-MM-ddTHH:mm:ss.fff", CultureInfo.InvariantCulture)))),
            diff.OrderBy(x=>x.Key.Catalog).ThenBy(x=>x.Key.Theme).Select(x=>new XElement("change",
                new XAttribute("c",x.Key.Catalog),new XAttribute("t",x.Key.Theme),new XAttribute("f",x.Value))));
        token.ThrowIfCancellationRequested();
        if (_submitted) throw new FormatException("Изменения уже отправлены.");
        _submitted = true;
        var result = await persons.QueryRequiredAsync<int>(SQLQueries.SAVE_ThemeGrants,
            new { Actor = _actor, Target = _target, Payload = xml.ToString(SaveOptions.DisableFormatting) },token);
        if (result.SingleOrDefault() != 1)
            throw new FormatException("Изменение не подтверждено. Проверьте актуальность прав и наличие другого ответственного.");
    }
}
