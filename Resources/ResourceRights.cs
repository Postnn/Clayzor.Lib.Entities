using System.Xml.Linq;
using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Entities.Resources;

/// <summary>Прямая запись о праве на узле или одном из его предков.</summary>
public sealed class ResourceRight
{
    /// <summary>Код сотрудника.</summary>
    public int EmployeeId { get; init; }
    /// <summary>Узел, на котором назначено право.</summary>
    public int ResourceId { get; init; }
    /// <summary>Разрешено делегирование.</summary>
    public bool Admin { get; init; }
    /// <summary>Автор назначения.</summary>
    public int EditorId { get; init; }
    /// <summary>Дата назначения в UTC.</summary>
    public DateTime? Edited { get; init; }
}

/// <summary>Изменения прямых прав одной карточки до сохранения.</summary>
public sealed class ResourceRights(int id, int actor, ResourceRight[] original, IReadOnlyList<ResourceGrant> grants, IReadOnlyList<ResourceGrant>? parent = null)
{
    private readonly Dictionary<int, string> _authors = [];
    private readonly Dictionary<int, int> _diff = [];
    private readonly Dictionary<int, string> _names = grants.ToDictionary(x => x.EmployeeId, x => x.Name);

    /// <summary>Снимок предков для проверки при сохранении.</summary>
    public static async Task<ResourceRights> ReadAsync(DbManager db, int id, int actor, IReadOnlyList<ResourceGrant> grants,
        CancellationToken token = default, int? parentId = null, DbManager? users = null)
    {
        var inherited = parentId is > 0 ? await ResourceAccess.ReadGrantsAsync(db, parentId.Value, token) : [];
        var snapshot = (await db.QueryRequiredAsync<ResourceRight>(SQLQueries.SELECT_ResourceGrantSnapshot, new { Id = id }, token)).ToArray();
        // Процедура может пропускать сотрудников. Дополняем отображение, не расширяя права оператора.
        var rights = new ResourceRights(id, actor, snapshot, grants, inherited);
        var missing = snapshot.Where(x => x.ResourceId == id && !rights._names.ContainsKey(x.EmployeeId)).ToArray();
        if (missing.Length == 0) return rights;
        var names = users == null ? [] : await Inventory.EmployeeSearchData.ReadNamesAsync(users,
            missing.SelectMany(x => new[] { x.EmployeeId, x.EditorId }), token);
        var labels = names.ToDictionary(x => x.Id, x => x.Name);
        foreach (var item in missing)
        {
            rights._names[item.EmployeeId] = labels.GetValueOrDefault(item.EmployeeId) ?? $"#{item.EmployeeId}";
            rights._authors[item.EmployeeId] = labels.GetValueOrDefault(item.EditorId) ?? $"#{item.EditorId}";
        }
        return rights;
    }

    /// <summary>Отличие от исходного состояния.</summary>
    public bool Modified => _diff.Count != 0;

    /// <summary>Нельзя менять себя и чужие права без делегирования.</summary>
    public bool CanEdit(int employee) => employee > 0 && employee != actor && grants.Any(x => x.EmployeeId == actor && x.Admin) && original.Any(x => x.EmployeeId == actor && x.Admin);

    /// <summary>Делегирование, полученное от предка, не снимается на дочернем узле.</summary>
    public bool InheritsAdmin(int employee) => original.Any(x => x.EmployeeId == employee && x.ResourceId != id && x.Admin);

    /// <summary>Разрешение, заданное именно на этом узле.</summary>
    public bool Direct(int employee) => Current(employee) >= 0;
    private int Initial(int employee) => original.FirstOrDefault(x => x.ResourceId == id && x.EmployeeId == employee) is { } own
        ? own.Admin ? 1 : 0 : -1;
    private int Current(int employee) => _diff.GetValueOrDefault(employee, Initial(employee));

    /// <summary>Обновляет только прямое разрешение, сохраняя унаследованное.</summary>
    public void Set(int employee, string name, bool? admin)
    {
        if (!CanEdit(employee)) return;
        if (!Direct(employee) && original.Any(x => x.EmployeeId == employee && x.ResourceId != id))
        {
            if (Initial(employee) >= 0 && admin == (Initial(employee) == 1)) _diff.Remove(employee);
            return;
        }
        var flag = admin == null ? -1 : admin.Value ? 1 : 0;
        if (flag == 0 && original.Any(x => x.EmployeeId == employee && x.ResourceId != id && x.Admin)) return;
        _names[employee] = name;
        if (flag == Initial(employee)) _diff.Remove(employee);
        else _diff[employee] = flag;
    }

    /// <summary>Действующие права с учётом локальных изменений.</summary>
    public ResourceGrant[] Rows() => _names.Select(pair =>
    {
        var inherited = original.Where(x => x.EmployeeId == pair.Key && x.ResourceId != id).ToArray();
        var own = Current(pair.Key);
        if (own < 0 && inherited.Length == 0) return null;
        var prior = (own < 0 ? parent : null)?.FirstOrDefault(g => g.EmployeeId == pair.Key)
            ?? grants.FirstOrDefault(g => g.EmployeeId == pair.Key);
        var direct = own < 0 ? null : original.FirstOrDefault(x => x.EmployeeId == pair.Key && x.ResourceId == id);
        return new ResourceGrant(pair.Key, pair.Value, own == 1 || inherited.Any(x => x.Admin),
            own < 0, prior?.Editor ?? (direct == null ? null : _authors.GetValueOrDefault(pair.Key)), prior?.Edited ?? direct?.Edited);
    }).OfType<ResourceGrant>().OrderBy(x => x.Name).ThenBy(x => x.EmployeeId).ToArray();

    /// <summary>Формирует снимок и изменения для общей транзакции.</summary>
    public string? Changes() => !Modified ? null : new XElement("rights",
        original.Select(x => new XElement("old", new XAttribute("id", x.EmployeeId), new XAttribute("source", x.ResourceId),
            new XAttribute("admin", x.Admin ? 1 : 0))),
        _diff.Select(x => new XElement("change", new XAttribute("id", x.Key), new XAttribute("flag", x.Value))))
        .ToString(SaveOptions.DisableFormatting);

    /// <summary>Список сотрудников с учётной записью для редактора прав.</summary>
    public static Task<IEnumerable<ResourceOption>> EmployeesAsync(DbManager users, int? id, string text, int limit, CancellationToken token) =>
        users.QueryRequiredAsync<ResourceOption>(SQLQueries.SELECT_ResourceEmployees, new { Id = id, Text = text, Limit = limit }, token);
}
