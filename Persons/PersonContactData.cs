using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Dapper;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Читает типы и контакты, вычисляет представление и выполняет адресные CRUD-команды.</summary>
public static class PersonContactData
{
    /// <summary>Возвращает пересечение фильтров типов и категорий.</summary>
    public static async Task<IReadOnlyList<PersonContactType>> ReadTypesAsync(DbManager db,
        IReadOnlyList<int> typeIds, IReadOnlyList<int> categoryIds, CancellationToken cancellationToken = default) =>
        (await db.QueryRequiredAsync<PersonContactType>(SQLQueries.SELECT_PersonContactTypes, new
        {
            TypeIdsXml = PersonLookupSelectionData.IdsXml(typeIds),
            CategoryIdsXml = PersonLookupSelectionData.IdsXml(categoryIds)
        }, cancellationToken)).ToArray();

    /// <summary>Читает существующий контакт или создаёт локальную модель для владельца.</summary>
    public static async Task<PersonContact?> ReadAsync(DbManager db, int id, int personId,
        CancellationToken cancellationToken = default)
    {
        if (id > 0)
            return (await db.QueryRequiredAsync<PersonContact>(SQLQueries.SELECT_PersonContact,
                new { Id = id, ContextPersonId = personId }, cancellationToken)).SingleOrDefault();
        if (id != 0 || personId <= 0) return null;
        return new PersonContact { PersonId = personId, OwnerPersonId = personId };
    }

    /// <summary>Вызывает fn_Лица_ФормированиеКонтакта для текущего снимка без записи.</summary>
    public static async Task<string> ComputeTextAsync(DbManager db, PersonContact contact, int viewKind = 0,
        CancellationToken cancellationToken = default) =>
        (await db.QueryRequiredAsync<string>(SQLQueries.SELECT_PersonContactText, Parameters(contact) with
        { ViewKind = (byte)viewKind }, cancellationToken)).FirstOrDefault() ?? "";

    /// <summary>Создаёт или изменяет контакт после проверки активной группы и свежей Windows-личности.</summary>
    public static async Task<PersonSaveOperationResult> SaveAsync(DbManager persons, DbManager users,
        string? windowsPrincipal, int contextPersonId, PersonContact contact, CancellationToken cancellationToken = default)
    {
        if (contextPersonId <= 0 || contact.OwnerPersonId != contextPersonId ||
            contact.Id > 0 && contact.PersonLinkId.HasValue == contact.PersonId.HasValue ||
            contact.Id == 0 && contact.PersonLinkId.HasValue == contact.PersonId.HasValue)
            return new(PersonSaveStatus.Denied, 0, [], "Owner");
        var errors = PersonContactRules.Validate(contact);
        if (errors.Count > 0) return new(PersonSaveStatus.Denied, 0, [], "Validation");
        var currentUser = await Employee.GetCurrentWithRolesAsync(users, windowsPrincipal, cancellationToken);
        if (currentUser is not { Id: > 0 }) return new(PersonSaveStatus.Denied, 0, [], "Employee");
        cancellationToken.ThrowIfCancellationRequested();
        var command = PersonContactRules.ForSave(contact);
        if (command.Id == 0)
        {
            var id = (await persons.QueryRequiredAsync<int?>(SQLQueries.INSERT_PersonContact,
                Parameters(command) with { ContextPersonId = contextPersonId }, cancellationToken)).SingleOrDefault();
            return id is > 0 ? new(PersonSaveStatus.Saved, id.Value, [], "Saved")
                : new(PersonSaveStatus.Denied, 0, [], "Owner");
        }
        var affected = await persons.RunDbAsync(SQLQueries.BATCH_PersonContactWrite, command,
            connection => connection.ExecuteAsync(new CommandDefinition(SQLQueries.UPDATE_PersonContact,
                Parameters(command) with
                {
                    ContextPersonId = contextPersonId, OriginalChangedAt = contact.ChangedAt,
                    OriginalChangedBy = contact.ChangedBy, CurrentEmployeeId = currentUser.Id
                }, cancellationToken: cancellationToken)));
        return affected == 1 ? new(PersonSaveStatus.Saved, command.Id, [], "Saved")
            : new(PersonSaveStatus.Conflict, 0, [], "Contact");
    }

    /// <summary>Удаляет конкретный контакт после свежей проверки сотрудника и владельца.</summary>
    public static async Task<PersonSaveOperationResult> DeleteAsync(DbManager persons, DbManager users,
        string? windowsPrincipal, int contextPersonId, PersonContact contact, CancellationToken cancellationToken = default)
    {
        if (contact.Id <= 0 || contextPersonId <= 0 || contact.OwnerPersonId != contextPersonId)
            return new(PersonSaveStatus.Denied, 0, [], "Owner");
        if (await Employee.GetCurrentWithRolesAsync(users, windowsPrincipal, cancellationToken) is not { Id: > 0 })
            return new(PersonSaveStatus.Denied, 0, [], "Employee");
        cancellationToken.ThrowIfCancellationRequested();
        var affected = await persons.RunDbAsync(SQLQueries.BATCH_PersonContactWrite, contact,
            connection => connection.ExecuteAsync(new CommandDefinition(SQLQueries.DELETE_PersonContact,
                new { contact.Id, ContextPersonId = contextPersonId, OwnerType = contact.OwnerPersonType,
                    OriginalChangedAt = contact.ChangedAt },
                cancellationToken: cancellationToken)));
        return affected == 1 ? new(PersonSaveStatus.Saved, contact.Id, [], "Deleted")
            : new(PersonSaveStatus.Conflict, 0, [], "Contact");
    }

    private static ContactParameters Parameters(PersonContact contact) => new()
    {
        Id = contact.Id, PersonId = contact.PersonId, PersonLinkId = contact.PersonLinkId,
        ContactTypeId = contact.ContactTypeId, CountryId = contact.CountryId,
        Zip = contact.Zip, Region = contact.Region, CityName = contact.CityName,
        CityNameRus = contact.CityNameRus, Address = contact.Address,
        CountryPhoneCode = contact.CountryPhoneCode, CityPhoneCode = contact.CityPhoneCode,
        PhoneNumber = contact.PhoneNumber, PhoneNumberAdd = contact.PhoneNumberAdd,
        OtherContact = contact.OtherContact, Comment = contact.Comment, OwnerType = contact.OwnerPersonType
    };

    private sealed record ContactParameters
    {
        public int Id { get; init; }
        public int? PersonId { get; init; }
        public int? PersonLinkId { get; init; }
        public int ContactTypeId { get; init; }
        public int? CountryId { get; init; }
        public string? Zip { get; init; }
        public string? Region { get; init; }
        public string? CityName { get; init; }
        public string? CityNameRus { get; init; }
        public string? Address { get; init; }
        public string? CountryPhoneCode { get; init; }
        public string? CityPhoneCode { get; init; }
        public string? PhoneNumber { get; init; }
        public string? PhoneNumberAdd { get; init; }
        public string? OtherContact { get; init; }
        public string? Comment { get; init; }
        public int ContextPersonId { get; init; }
        public DateTime? OriginalChangedAt { get; init; }
        public int? OriginalChangedBy { get; init; }
        public int CurrentEmployeeId { get; init; }
        public int OwnerType { get; init; }
        public byte ViewKind { get; init; }
    }
}
