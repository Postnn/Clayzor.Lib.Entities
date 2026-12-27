using System.ComponentModel.DataAnnotations.Schema;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.MedicalTests;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Краткая контактная строка подсказки лица.</summary>
public sealed record PersonInfoContact(string Type, string Text, string PhoneNumber, string Note, int Order,
    bool InDictionary, int ContactType);

/// <summary>Краткие сведения лица, доступные текущему пользователю.</summary>
public sealed record PersonInfo(int Id, string Name, bool HasLogotypes,
    string? EmployeeName, string? LastPassageReader, DateTime? LastPassageAt, IReadOnlyList<PersonInfoContact> Contacts);

/// <summary>Последняя фотография лица с владельцем и версией.</summary>
public sealed class PersonLogotype
{
    /// <summary>Код лица-владельца.</summary>
    [Column("КодЛица")] public int PersonId { get; set; }
    /// <summary>Код фотографии.</summary>
    [Column("КодЛоготипаЛица")] public int PhotoId { get; set; }
    /// <summary>Содержимое изображения.</summary>
    [Column("Логотип")] public byte[] Bytes { get; set; } = [];
    /// <summary>Дата сохранения фотографии.</summary>
    [Column("ДатаСохранения")] public DateTime? ChangedAt { get; set; }
}

/// <summary>Читает краткие сведения лица после проверки уровня доступа.</summary>
public static class PersonInfoData
{
    static PersonInfoData()
    {
        DapperColumnMapper.RegisterColumnMap<PersonContactRow>();
        DapperColumnMapper.RegisterColumnMap<EmployeeContactRow>();
        DapperColumnMapper.RegisterColumnMap<PersonLogotype>();
    }

    /// <summary>Возвращает сведения либо null при отсутствии лица или доступа.</summary>
    public static async Task<PersonInfo?> ReadAsync(DbManager persons, DbManager users, int personId,
        CancellationToken cancellationToken = default)
    {
        if (personId <= 0) return null;
        var access = await PersonAccessData.ReadSnapshotAsync(persons, personId, cancellationToken);
        if (access is null || access.Level == PersonAccessLevel.None) return null;
        var person = (await persons.QueryRequiredAsync<PersonRow>(SQLQueries.SELECT_PersonInfo,
            new { PersonId = personId }, cancellationToken)).SingleOrDefault();
        if (person is null) return null;

        var contacts = (await persons.QueryRequiredStoredProcAsync<PersonContactRow>(SQLQueries.SP_PersonInfoContacts,
            new { кодЛица = personId }, cancellationToken)).Select(row =>
                new PersonInfoContact(row.Type, row.Text, PersonPhone(row), row.Note, row.Order, true, row.ContactType)).ToList();
        string? employeeName = null;
        string? passageReader = null;
        DateTime? passageAt = null;
        if (person.CardType == 2)
        {
            var employees = (await users.QueryRequiredAsync<EmployeeRow>(SQLQueries.SELECT_PersonInfoEmployee,
                new { PersonId = personId, EmployeeId = (int?)null }, cancellationToken)).ToList();
            var employee = employees.Count == 1 ? employees[0] : null;
            if (employee is not null)
            {
                employeeName = employee.Name;
                var passage = (await users.QueryRequiredAsync<PassageRow>(SQLQueries.SELECT_PersonInfoLastPassage,
                    new { EmployeeId = employee.Id }, cancellationToken)).SingleOrDefault();
                passageReader = passage?.Reader;
                passageAt = passage?.PassedAt;
                var employeeContacts = await users.QueryRequiredStoredProcAsync<EmployeeContactRow>(SQLQueries.SP_PersonInfoEmployeeContacts,
                    new { КодСотрудника = employee.Id, КодТелефоннойСтанцииЗвонящего = (int?)null }, cancellationToken);
                contacts.AddRange(employeeContacts.Select(row =>
                    new PersonInfoContact(row.Type, row.Text, row.ContactType == -1 ? row.Text : "", row.Note, row.Order,
                        row.InDictionary, row.ContactType)));
            }
        }
        var hasLogo = (await persons.QueryRequiredAsync<int>(SQLQueries.SELECT_PersonInfoLogotypeCount,
            new { PersonId = personId }, cancellationToken)).Single() > 0;
        return new(person.Id, person.Name, hasLogo, employeeName, passageReader, passageAt,
            contacts.OrderBy(row => row.Order).ToArray());
    }

    /// <summary>Возвращает только псевдоним после проверки доступа, без контактов и данных сотрудника.</summary>
    public static async Task<string?> ReadNameAsync(DbManager persons, int personId,
        CancellationToken cancellationToken = default)
    {
        if (personId <= 0) return null;
        var access = await PersonAccessData.ReadSnapshotAsync(persons, personId, cancellationToken);
        if (access is null || access.Level == PersonAccessLevel.None) return null;
        var person = (await persons.QueryRequiredAsync<PersonRow>(SQLQueries.SELECT_PersonInfo,
            new { PersonId = personId }, cancellationToken)).SingleOrDefault();
        return person?.Name;
    }

    /// <summary>Возвращает последний логотип только при доступе к лицу.</summary>
    public static async Task<byte[]?> ReadLogotypeAsync(DbManager persons, int personId,
        CancellationToken cancellationToken = default)
    {
        if (personId <= 0) return null;
        var access = await PersonAccessData.ReadSnapshotAsync(persons, personId, cancellationToken);
        if (access is null || access.Level == PersonAccessLevel.None) return null;
        return (await persons.QueryRequiredAsync<byte[]>(SQLQueries.SELECT_PersonInfoLogotype,
            new { PersonId = personId }, cancellationToken)).FirstOrDefault();
    }

    /// <summary>Возвращает последнюю фотографию по пересечению лица и phId после проверки владельца.</summary>
    public static async Task<PersonLogotype?> ReadLogotypeEntryAsync(DbManager persons, int? personId, int? photoId,
        CancellationToken cancellationToken = default)
    {
        if (personId is <= 0 || photoId is <= 0 || personId is null && photoId is null) return null;
        var ownerId = personId ?? (await persons.QueryRequiredAsync<int>(SQLQueries.SELECT_PersonLogotypeOwner,
            new { PhotoId = photoId }, cancellationToken)).SingleOrDefault();
        if (ownerId <= 0) return null;
        var access = await PersonAccessData.ReadSnapshotAsync(persons, ownerId, cancellationToken);
        if (access is null || access.Level == PersonAccessLevel.None) return null;
        return (await persons.QueryRequiredAsync<PersonLogotype>(SQLQueries.SELECT_PersonLogotypeEntry,
            new { PersonId = ownerId, PhotoId = photoId }, cancellationToken)).FirstOrDefault();
    }

    private static string PersonPhone(PersonContactRow row) => row.ContactType is >= 20 and <= 39 &&
        !string.IsNullOrWhiteSpace(row.PhoneNumber)
        ? row.PhoneNumber.StartsWith('+') ? row.PhoneNumber : "+" + row.PhoneNumber
        : "";

    private sealed class PersonRow
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public int CardType { get; set; }
    }

    private sealed class EmployeeRow
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
    }

    private sealed class PassageRow
    {
        public string? Reader { get; set; }
        public DateTime? PassedAt { get; set; }
    }

    private sealed class PersonContactRow
    {
        [Column("КодТипаКонтакта")] public int ContactType { get; set; }
        [Column("ТипКонтакта")] public string Type { get; set; } = "";
        [Column("Контакт")] public string Text { get; set; } = "";
        [Column("НомерМеждународный")] public string PhoneNumber { get; set; } = "";
        [Column("Примечание")] public string Note { get; set; } = "";
        [Column("Порядок")] public int Order { get; set; }
    }

    private sealed class EmployeeContactRow
    {
        [Column("КодТипаКонтакта")] public int ContactType { get; set; }
        [Column("ТипКонтакта")] public string Type { get; set; } = "";
        [Column("Контакт")] public string Text { get; set; } = "";
        [Column("ТелефонныйНомер")] public string PhoneNumber { get; set; } = "";
        [Column("Примечание")] public string Note { get; set; } = "";
        [Column("Порядок")] public int Order { get; set; }
        [Column("ВСправочнике")] public bool InDictionary { get; set; }
    }
}
