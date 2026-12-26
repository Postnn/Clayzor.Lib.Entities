namespace Clayzor.Lib.Entities.Persons;

/// <summary>Текущая карточка физлица для сравнения сотрудника.</summary>
public sealed record PersonEmployeeCard(string? LastName, string? FirstName, string? MiddleName, char? Gender)
{
    /// <summary>Пустая карточка для материализации чтения.</summary>
    public PersonEmployeeCard() : this(null, null, null, null) { }
}

/// <summary>Данные сотрудника как источника сравнения.</summary>
public sealed record PersonEmployeeDetails(string FullName, string? LastName, string? FirstName,
    string? MiddleName, char? Gender, int? PersonId)
{
    /// <summary>Пустой сотрудник для материализации чтения.</summary>
    public PersonEmployeeDetails() : this("", null, null, null, null, null) { }
}

/// <summary>Место работы организации с названием и должностью.</summary>
public sealed record PersonWorkplace(int OrganizationId, string Organization, string? Position)
{
    /// <summary>Пустое место работы для материализации чтения.</summary>
    public PersonWorkplace() : this(0, "", null) { }
}

/// <summary>Снимок сотрудника и связанного лица.</summary>
public sealed record PersonEmployeeSnapshot(string? Nickname, PersonEmployeeCard? Card,
    PersonEmployeeDetails Employee, IReadOnlyList<PersonWorkplace> EmployeePositions,
    IReadOnlyList<PersonWorkplace> PersonPositions);

/// <summary>Различие скалярного поля в направлении сотрудник → лицо.</summary>
public sealed record PersonFieldDifference(string Field, string? Source, string? Target);

/// <summary>Место работы, которое есть у сотрудника и отсутствует у лица.</summary>
public sealed record PersonWorkplaceDifference(int OrganizationId, string Organization, string? Position);

/// <summary>Результат сравнения без изменения данных.</summary>
public sealed record PersonComparisonResult(bool HasCurrentCard, IReadOnlyList<PersonFieldDifference> Fields,
    IReadOnlyList<PersonWorkplaceDifference> Workplaces)
{
    /// <summary>Есть хотя бы одно различие.</summary>
    public bool HasDifferences => Fields.Count > 0 || Workplaces.Count > 0;
}

/// <summary>Исход чтения и проверки пары сотрудник ↔ лицо.</summary>
public enum PersonComparisonReadStatus
{
    /// <summary>Пара подтверждена.</summary>
    Ready,
    /// <summary>Лицо не найдено или недоступно.</summary>
    AccessDenied,
    /// <summary>Сотрудник не найден.</summary>
    EmployeeNotFound,
    /// <summary>Сотрудник связан с другим лицом.</summary>
    NotLinked
}

/// <summary>Результат проверки пары и доступного снимка.</summary>
public sealed record PersonComparisonReadResult(PersonComparisonReadStatus Status, PersonEmployeeSnapshot? Snapshot);

/// <summary>Сравнивает сотрудника с физлицом только для чтения.</summary>
public static class PersonEmployeeComparison
{
    /// <summary>Сравнивает псевдоним, ФИО, пол и только отсутствующие у лица места работы сотрудника.</summary>
    public static PersonComparisonResult Compare(PersonEmployeeSnapshot snapshot)
    {
        var fields = new List<PersonFieldDifference>();
        var employee = snapshot.Employee;
        Add(fields, "Псевдоним", employee.FullName, snapshot.Nickname ?? "");
        if (snapshot.Card is { } card)
        {
            Add(fields, "Фамилия", employee.LastName, card.LastName);
            Add(fields, "Имя", employee.FirstName, card.FirstName);
            Add(fields, "Отчество", employee.MiddleName, card.MiddleName);
            Add(fields, "Пол", employee.Gender?.ToString(), card.Gender?.ToString());
        }

        var workplaces = snapshot.EmployeePositions.Where(employeePosition =>
            !snapshot.PersonPositions.Any(personPosition => SameWorkplace(employeePosition, personPosition)))
            .Select(position => new PersonWorkplaceDifference(position.OrganizationId, position.Organization, position.Position))
            .ToArray();
        return new(snapshot.Card is not null, fields, workplaces);
    }

    private static bool SameWorkplace(PersonWorkplace left, PersonWorkplace right) =>
        left.OrganizationId == right.OrganizationId &&
        string.Equals(left.Position ?? "", right.Position ?? "", StringComparison.InvariantCultureIgnoreCase);

    private static void Add(ICollection<PersonFieldDifference> fields, string name, string? source, string? target)
    {
        if (!string.Equals(source, target, StringComparison.Ordinal)) fields.Add(new(name, source, target));
    }
}
