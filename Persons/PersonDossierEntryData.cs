using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Внутренний исход открытия досье.</summary>
public enum PersonDossierEntryStatus
{
    /// <summary>Лицо доступно.</summary>
    Ready,
    /// <summary>Сотрудник существует, но связанного лица нет.</summary>
    EmployeeWithoutPerson,
    /// <summary>Лицо не найдено.</summary>
    PersonNotFound,
    /// <summary>Сотрудник не найден.</summary>
    EmployeeNotFound,
    /// <summary>Доступ к лицу запрещён.</summary>
    AccessDenied,
    /// <summary>Ключи относятся к разным людям.</summary>
    Conflict
}

/// <summary>Согласованное состояние заголовка и секций досье.</summary>
public sealed record PersonDossierEntry(PersonDossierEntryStatus Status, int? PersonId, int? EmployeeId,
    string Title, string? PersonName, string? EmployeeName, bool ShowMainMenu, int? CardType = null,
    int? TerritoryId = null);

/// <summary>Разрешает ключи досье и читает только разрешённые сведения.</summary>
public static class PersonDossierEntryData
{
    /// <summary>Открывает лицо по его коду либо сотрудника с приоритетом employeeId.</summary>
    public static async Task<PersonDossierEntry> ResolveAsync(DbManager persons, DbManager users,
        int? personId, int? employeeId, bool showMainMenu, CancellationToken cancellationToken = default)
    {
        if (employeeId is > 0)
        {
            var employee = (await users.QueryRequiredAsync<EmployeeRow>(SQLQueries.SELECT_PersonDossierEmployee,
                new { EmployeeId = employeeId.Value }, cancellationToken)).SingleOrDefault();
            if (employee is null)
                return new(PersonDossierEntryStatus.EmployeeNotFound, null, employeeId,
                    $"{employeeId} Сотрудник недоступен", null, null, showMainMenu);
            if (personId.HasValue && employee.PersonId != personId)
                return new(PersonDossierEntryStatus.Conflict, null, null,
                    "Несовместимые параметры досье", null, null, showMainMenu);
            if (employee.PersonId is > 0)
                return await ReadPersonAsync(persons, users, employee.PersonId.Value, employee.Id, showMainMenu, cancellationToken);
            if (personId.HasValue)
                return new(PersonDossierEntryStatus.Conflict, null, null,
                    "Несовместимые параметры досье", null, null, showMainMenu);
            return new(PersonDossierEntryStatus.EmployeeWithoutPerson, null, employee.Id,
                $"{employee.Id} {employee.Name}", null, employee.Name, showMainMenu);
        }
        if (personId is > 0)
            return await ReadPersonAsync(persons, users, personId.Value, null, showMainMenu, cancellationToken);
        throw new FormatException("Не указан код лица или сотрудника.");
    }

    private static async Task<PersonDossierEntry> ReadPersonAsync(DbManager persons, DbManager users,
        int personId, int? employeeId, bool showMainMenu, CancellationToken cancellationToken)
    {
        var access = await PersonAccessData.ReadSnapshotAsync(persons, personId, cancellationToken);
        if (access is null)
            return new(PersonDossierEntryStatus.PersonNotFound, null, null,
                $"{personId} Лицо не найдено", null, null, showMainMenu);
        if (access.Level == PersonAccessLevel.None)
            return new(PersonDossierEntryStatus.AccessDenied, null, null,
                $"{personId} Лицо недоступно", null, null, showMainMenu);
        var person = (await persons.QueryRequiredAsync<PersonRow>(SQLQueries.SELECT_PersonInfo,
            new { PersonId = personId }, cancellationToken)).SingleOrDefault();
        if (person is null)
            return new(PersonDossierEntryStatus.PersonNotFound, null, null,
                $"{personId} Лицо не найдено", null, null, showMainMenu);
        string? employeeName = null;
        if (person.CardType == 2)
        {
            var employees = (await users.QueryRequiredAsync<EmployeeLinkRow>(SQLQueries.SELECT_PersonInfoEmployee,
                new { PersonId = personId, EmployeeId = employeeId }, cancellationToken)).ToList();
            if (employeeId is > 0 && employees.Count != 1)
                return new(PersonDossierEntryStatus.Conflict, null, null,
                    "Связь сотрудника с лицом изменилась", null, null, showMainMenu);
            var employee = employees.Count == 1 ? employees[0] : null;
            if (employee is not null)
            {
                employeeId = employee.Id;
                employeeName = employee.Name;
            }
        }
        else
        {
            employeeId = null;
        }
        return new(PersonDossierEntryStatus.Ready, person.Id, employeeId,
            $"{person.Id} {person.Name}", person.Name, employeeName, showMainMenu, person.CardType, person.TerritoryId);
    }

    private sealed class EmployeeRow
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public int? PersonId { get; set; }
    }

    private sealed class EmployeeLinkRow
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
    }

    private sealed class PersonRow
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public int CardType { get; set; }
        public int? TerritoryId { get; set; }
    }
}
