using Clayzor.Lib.Entities.Inventory;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Фактические права на лицо без сведений из закрытых разделов.</summary>
public sealed record PersonAccessSnapshot(int PersonId, PersonAccessLevel Level, bool Verified)
{
    /// <summary>Фактический тип лица, если он прочитан снимком доступа.</summary>
    public int PersonType { get; init; }

    /// <summary>Снимок доступа с типом лица.</summary>
    public PersonAccessSnapshot(int PersonId, PersonAccessLevel Level, bool Verified, int PersonType)
        : this(PersonId, Level, Verified) => this.PersonType = PersonType;
}

/// <summary>Снимок сотрудника и лица, связанный с поколением чтения.</summary>
public sealed record PersonAccessContext(Employee? CurrentUser, PersonAccessSnapshot Snapshot, long Generation);

/// <summary>Вычисляет доступ к разделам и командам по уровню и effective roles.</summary>
public static class PersonAccessPolicy
{
    private static readonly Роли[] PersonAdministrators = [Роли.Администратор_Лиц, Роли.Секретарь];
    private static readonly Роли[] ProjectRoles =
    [
        Роли.Аудитор_реализации, Роли.Финансист_реализации,
        Роли.Аудитор_платежей, Роли.Финансист_платежей,
        Роли.Аудитор_кассы, Роли.Финансист_кассы
    ];

    /// <summary>Уровень выше нуля обязателен для получения данных досье.</summary>
    public static bool CanReadDossier(PersonAccessContext context) =>
        context.CurrentUser is { Id: > 0 } && context.Snapshot.Level > PersonAccessLevel.None;

    /// <summary>Порог раздела выбирается по фактической проверенности лица.</summary>
    public static bool CanUseSection(PersonAccessLevel level, bool verified, int minChecked, int minNotChecked) =>
        level > PersonAccessLevel.None && (int)level >= (verified ? minChecked : minNotChecked);

    /// <summary>Изменение контакта допускает ветку порога либо ветку автора последнего изменения.</summary>
    public static bool CanEditContact(PersonAccessLevel level, bool sectionGranted, int? changedBy, int currentEmployeeId) =>
        level >= PersonAccessLevel.ResponsibleForPerson && sectionGranted ||
        level >= PersonAccessLevel.CanView && currentEmployeeId > 0 && changedBy == currentEmployeeId;

    /// <summary>Проверка лица доступна только администратору уровня 4.</summary>
    public static bool CanCheckPerson(PersonAccessLevel level) => level == PersonAccessLevel.Administrator;

    /// <summary>Удаление требует уровня 4 либо уровня 3 для непроверенного лица.</summary>
    public static bool CanDeletePerson(PersonAccessLevel level, bool verified) =>
        level > PersonAccessLevel.Secretary || level == PersonAccessLevel.Secretary && !verified;

    /// <summary>Пункт меню требует хотя бы одну роль из динамического списка в области лица или глобально.</summary>
    public static bool HasMenuRole(Employee employee, IEnumerable<int> roleIds, int personId) =>
        roleIds.Any(roleId => employee.HasRole((Роли)roleId, EmployeeRoleScope.PersonOrGlobal, personId));

    /// <summary>Продолжение при полном дубле проверяется через роли 11/12, а не через уровень 2.</summary>
    public static bool CanConfirmDuplicate(Employee employee, int personId) =>
        PersonAdministrators.Any(role => employee.HasRole(role, EmployeeRoleScope.PersonOrGlobal, personId));

    /// <summary>Выбор бизнес-проекта использует роли 71–76 в любой области.</summary>
    public static bool CanSelectBusinessProject(Employee employee) =>
        ProjectRoles.Any(role => employee.HasRole(role, EmployeeRoleScope.Any));

    /// <summary>Выбор ответственных при создании требует роли 11 или 12, пока область нового лица ещё не задана.</summary>
    public static bool CanAssignOnCreate(Employee? employee) =>
        employee is { Id: > 0 } && PersonAdministrators.Any(role => employee.HasRole(role, EmployeeRoleScope.Any));
}
