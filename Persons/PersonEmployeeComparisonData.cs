using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Читает сотрудника и связанное лицо после проверки связи и доступа.</summary>
public static class PersonEmployeeComparisonData
{
    /// <summary>Возвращает снимок только после подтверждения доступа к лицу и связи сотрудника.</summary>
    public static async Task<PersonComparisonReadResult> ReadAsync(DbManager persons, DbManager users,
        int personId, int employeeId, CancellationToken cancellationToken = default)
    {
        if (personId <= 0 || employeeId <= 0) return new(PersonComparisonReadStatus.AccessDenied, null);
        var access = await PersonAccessData.ReadSnapshotAsync(persons, personId, cancellationToken);
        if (access is null || access.Level == PersonAccessLevel.None)
            return new(PersonComparisonReadStatus.AccessDenied, null);
        var employee = (await users.QueryRequiredAsync<PersonEmployeeDetails>(SQLQueries.SELECT_PersonEmployeeComparison,
            new { EmployeeId = employeeId }, cancellationToken)).SingleOrDefault();
        if (employee is null) return new(PersonComparisonReadStatus.EmployeeNotFound, null);
        if (employee.PersonId != personId) return new(PersonComparisonReadStatus.NotLinked, null);

        var card = (await persons.QueryRequiredAsync<PersonEmployeeCard>(SQLQueries.SELECT_PersonEmployeeCurrentCard,
            new { PersonId = personId }, cancellationToken)).FirstOrDefault();
        var employeePositions = (await users.QueryRequiredAsync<PersonWorkplace>(SQLQueries.SELECT_PersonEmployeePositions,
            new { EmployeeId = employeeId }, cancellationToken)).ToArray();
        var organizationNames = employeePositions.Length == 0 ? [] :
            (await persons.QueryRequiredAsync<PersonWorkplace>(SQLQueries.SELECT_PersonOrganizationNames,
                new { IdsXml = PersonLookupSelectionData.IdsXml(employeePositions.Select(position => position.OrganizationId)) },
                cancellationToken)).ToDictionary(row => row.OrganizationId, row => row.Organization);
        employeePositions = employeePositions.Where(position => organizationNames.ContainsKey(position.OrganizationId)).Select(position => position with
        {
            Organization = organizationNames[position.OrganizationId]
        }).ToArray();
        var personPositions = (await persons.QueryRequiredAsync<PersonWorkplace>(SQLQueries.SELECT_PersonCurrentPositions,
            new { PersonId = personId }, cancellationToken)).ToArray();
        var nickname = await PersonInfoData.ReadNameAsync(persons, personId, cancellationToken);
        if (nickname is null) return new(PersonComparisonReadStatus.AccessDenied, null);
        return new(PersonComparisonReadStatus.Ready,
            new PersonEmployeeSnapshot(nickname, card, employee, employeePositions, personPositions));
    }
}
