using Clayzor.Lib.DALC;
using System.Xml.Linq;

namespace Clayzor.Lib.Entities.Inventory;

/// <summary>Состояние назначения и занятости на момент подтверждения.</summary>
public sealed class EmployeeWorkplace
{
    private readonly XElement _state;
    private readonly string _xml;
    private readonly int _employee;
    private readonly int? _source, _target;

    private EmployeeWorkplace(string xml, int employee, int? source, int? target)
    {
        _xml = xml;
        _state = XElement.Parse(xml);
        _employee = employee;
        _source = source;
        _target = target;
    }

    /// <summary>Сотрудник.</summary>
    public string Name => (string?)_state.Element("Employee") ?? "";
    /// <summary>Изменивший сотрудник.</summary>
    public int? ChangedBy => (int?)_state.Element("ChangedBy");
    /// <summary>ФИО автора.</summary>
    public string? Editor => (string?)_state.Element("Editor");
    /// <summary>Время изменения.</summary>
    public DateTime? ChangedAt => (DateTime?)_state.Element("ChangedAt");
    /// <summary>Признак компьютеризированного места.</summary>
    public bool Computer => (int?)_state.Element("PlaceType") == 1;
    /// <summary>Работа организована.</summary>
    public bool Organized => (bool?)_state.Element("Organized") == true;
    /// <summary>На исходном месте не останется работающих сотрудников.</summary>
    public bool Protected => (bool?)_state.Element("Protected") == true;

    /// <summary>Читает данные для указанной пары без сохранения блокировок во время диалога.</summary>
    public static async Task<EmployeeWorkplace?> ReadAsync(DbManager db, int employee, int? source, int? target)
    {
        if (employee <= 0 || source <= 0 || target <= 0) return null;
        var xml = (await db.QueryRequiredAsync<string>(SQLQueries.SELECT_WorkplaceState,
            new { EmployeeId = employee, Source = source, Target = target })).SingleOrDefault();
        return string.IsNullOrEmpty(xml) ? null : new(xml, employee, source, target);
    }

    /// <summary>Определяет запрет, необходимость подтверждения и отсутствие изменений.</summary>
    public (bool Blocked, bool Unchanged, string? Message) Check()
    {
        var group = (string?)_state.Element("GroupName");
        var places = _state.Elements("Place").ToArray();
        if (_target == null && _source == null) return (true, false, "Для сохранения необходимо выбрать рабочее место.");
        if (_target == _source || _source == null && places.Any(p => (int?)p.Element("Id") == _target))
            return (false, true, null);
        if (Protected) return (true, false, "Невозможно удалить или сменить рабочее место, так как на нём организована работа.");
        if (_state.Element("GroupId") != null && group == null) return (true, false, "Группа сотрудника недоступна.");
        if (_target == null)
            return (false, false, (group != null && places.Length == 1
                ? $"{Name} является членом группы {group}. Вы подтверждаете выход из группы? " : "") +
                "Вы уверены, что хотите удалить рабочее место?");
        var occupants = _state.Elements("Occupant").ToArray();
        var groups = occupants.Where(x => x.Element("PersonId") == null).ToArray();
        var other = groups.FirstOrDefault(x => (int?)x.Element("Id") != (int?)_state.Element("GroupId"));
        var colleagues = Computer ? string.Join(" ,", occupants.Where(x => x.Element("PersonId") != null)
            .Select(x => (string?)x.Element("Name"))) : "";
        if (group != null && other != null)
            return (true, false, $"Вы пытаетесь назначить группе {group} рабочее место, на котором уже работает группа {other.Element("Name")?.Value}. Выполнить данную операцию невозможно!");
        if (group != null && colleagues.Length != 0)
            return (false, false, $"На рабочем месте работают сотрудники, которые не являются членами группы {group}. Вы подтверждаете, что сотрудники {colleagues} являются членами группы посменной работы {group}?");
        if (group == null && other != null)
            return (false, false, $"Вы назначаете {Name} на рабочее место группы {other.Element("Name")?.Value}. Вы подтверждаете, что {Name} является членом группы {other.Element("Name")?.Value}?");
        if (group == null && colleagues.Length != 0)
            return (false, false, $"Вы назначаете {Name} на рабочее место, на котором посменно работают {colleagues}. Вы подтверждаете, что {Name} работает посменно с {colleagues}?");
        return (false, false, null);
    }

    /// <summary>Проверяет текущего сотрудника, роли 31/43/32 и область компании.</summary>
    public static async Task<bool> HasAccessAsync(DbManager db, int employee, int actorId, string? login,
        CancellationToken cancellationToken = default)
    {
        if (employee <= 0 || actorId <= 0 || string.IsNullOrWhiteSpace(login)) return false;
        return (await db.QueryRequiredAsync<int>(SQLQueries.SELECT_WorkplaceAccess,
            new { EmployeeId = employee, ActorId = actorId, Login = login }, cancellationToken)).FirstOrDefault() == 1;
    }

    /// <summary>Читает состояние только после проверки права; отказ не подменяется пустым местом.</summary>
    public static async Task<EmployeeWorkplace?> ReadAuthorizedAsync(DbManager db, string? login, int actorId,
        int employee, int? source, int? target, CancellationToken cancellationToken = default) =>
        await HasAccessAsync(db, employee, actorId, login, cancellationToken)
            ? await ReadAsync(db, employee, source, target) : null;

    /// <summary>Повторно сверяет состояние под блокировкой и меняет только исходную связь.</summary>
    public async Task<bool> SaveAsync(DbManager db, string? login, int actorId, bool confirmed)
    {
        var check = Check();
        if (check.Blocked || check.Unchanged || !confirmed && check.Message != null ||
            !await HasAccessAsync(db, _employee, actorId, login)) return false;
        return await db.ExecuteWriteScalarAsync<int>(SQLQueries.UPDATE_WorkplaceState, new
        {
            EmployeeId = _employee, Source = _source, Target = _target, Expected = _xml, ActorId = actorId, Login = login
        }) == 1;
    }
}
