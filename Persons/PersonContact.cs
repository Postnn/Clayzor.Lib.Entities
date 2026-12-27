namespace Clayzor.Lib.Entities.Persons;

/// <summary>Редактируемый контакт лица или связи; ContactText является вычисляемым представлением.</summary>
public sealed record PersonContact
{
    /// <summary>Код контакта.</summary>
    public int Id { get; set; }
    /// <summary>Код лица для прямого контакта; NULL у контакта связи.</summary>
    public int? PersonId { get; set; }
    /// <summary>Код связи для контакта связи.</summary>
    public int? PersonLinkId { get; set; }
    /// <summary>Код типа контакта.</summary>
    public int ContactTypeId { get; set; }
    /// <summary>Вычисленный текст контакта.</summary>
    public string ContactText { get; set; } = "";
    /// <summary>Текст контакта в Rus/Lat.</summary>
    public string ContactTextRL { get; set; } = "";
    /// <summary>Страна адреса.</summary>
    public int? CountryId { get; set; }
    /// <summary>Почтовый индекс.</summary>
    public string Zip { get; set; } = "";
    /// <summary>Регион.</summary>
    public string Region { get; set; } = "";
    /// <summary>Город.</summary>
    public string CityName { get; set; } = "";
    /// <summary>Город на русском.</summary>
    public string CityNameRus { get; set; } = "";
    /// <summary>Адрес.</summary>
    public string Address { get; set; } = "";
    /// <summary>Код страны телефона.</summary>
    public string CountryPhoneCode { get; set; } = "";
    /// <summary>Код города.</summary>
    public string CityPhoneCode { get; set; } = "";
    /// <summary>Местный номер.</summary>
    public string PhoneNumber { get; set; } = "";
    /// <summary>Добавочный.</summary>
    public string PhoneNumberAdd { get; set; } = "";
    /// <summary>Корпоративный номер только для чтения и редактирования модели.</summary>
    public string PhoneNumberCorporative { get; set; } = "";
    /// <summary>Другой контакт.</summary>
    public string OtherContact { get; set; } = "";
    /// <summary>Примечание.</summary>
    public string Comment { get; set; } = "";
    /// <summary>Автор последнего изменения.</summary>
    public int? ChangedBy { get; set; }
    /// <summary>Дата последнего изменения.</summary>
    public DateTime? ChangedAt { get; set; }
    /// <summary>Фактический владелец контакта или родитель связи.</summary>
    public int OwnerPersonId { get; set; }
    /// <summary>Уровень доступа к владельцу.</summary>
    public int AccessLevel { get; set; }
    /// <summary>Уровень владельца достаточен для его фактической секции контактов.</summary>
    public bool SectionGranted { get; set; }
    /// <summary>Фактический тип владельца: 1 — ЮЛ, 2 — ФЛ.</summary>
    public int OwnerPersonType { get; set; }
}

/// <summary>Тип контакта из пересечения фильтров ID и категории.</summary>
public sealed record PersonContactType
{
    /// <summary>Код типа.</summary>
    public int Id { get; init; }
    /// <summary>Русская подпись.</summary>
    public string Name { get; init; } = "";
    /// <summary>Категория.</summary>
    public int Category { get; init; }
}

/// <summary>Групповые правила контактов и формирование команды без скрытых полей.</summary>
public static class PersonContactRules
{
    /// <summary>Проверяет группы 19/20, 39/40, 50, 53/54, email, URL и примечание.</summary>
    public static IReadOnlyList<string> Validate(PersonContact contact)
    {
        var errors = new List<string>();
        if (contact.ContactTypeId <= 0) errors.Add("Укажите тип контакта.");
        if (contact.ContactTypeId < 20)
        {
            if (contact.CountryId is not > 0) errors.Add("Укажите страну адреса.");
            Length(errors, contact.Zip, 6, "Индекс");
            Length(errors, contact.Region, 50, "Регион");
            Length(errors, contact.CityName, 50, "Город");
            Length(errors, contact.CityNameRus, 50, "Город на русском");
            Length(errors, contact.Address, 300, "Адрес");
        }
        else if (contact.ContactTypeId < 40)
            errors.AddRange(PersonPhoneData.Validate(new(contact.CountryPhoneCode, contact.CityPhoneCode,
                contact.PhoneNumber) { Extension = contact.PhoneNumberAdd }));
        else if (contact.ContactTypeId < 54)
        {
            if (string.IsNullOrWhiteSpace(contact.ContactText)) errors.Add("Укажите текст контакта.");
            Length(errors, contact.ContactText, 300, "Текст контакта");
            if (contact.ContactTypeId == 40)
                foreach (var email in contact.ContactText.Split(';', StringSplitOptions.TrimEntries))
                    if (!ValidEmail(email)) errors.Add($"Некорректный email: {email}");
            if (contact.ContactTypeId == 50 &&
                (!Uri.TryCreate(contact.ContactText, UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https")))
                errors.Add("Некорректный HTTP-адрес.");
        }
        else if (contact.ContactTypeId == 54)
        {
            if (string.IsNullOrWhiteSpace(contact.OtherContact)) errors.Add("Укажите другой контакт.");
            Length(errors, contact.OtherContact, 120, "Другой контакт");
        }
        else errors.Add("Неизвестный тип контакта.");
        Length(errors, contact.Comment, 300, "Примечание");
        return errors;
    }

    /// <summary>Оставляет только разрешённые поля группы и переносит текст 40–53 в OtherContact.</summary>
    public static PersonContact ForSave(PersonContact contact)
    {
        var result = contact with { ContactTextRL = contact.ContactTextRL ?? "" };
        if (result.ContactTypeId >= 20)
        {
            result.CountryId = 0; result.Zip = result.Region = result.CityName = result.CityNameRus = result.Address = "";
        }
        if (result.ContactTypeId < 20 || result.ContactTypeId >= 40)
            result.CountryPhoneCode = result.CityPhoneCode = result.PhoneNumber = result.PhoneNumberAdd =
                result.PhoneNumberCorporative = "";
        if (result.ContactTypeId is >= 40 and < 54) result.OtherContact = result.ContactText;
        if (result.ContactTypeId < 40) result.OtherContact = "";
        return result;
    }

    /// <summary>Формирует ответ DocView из подтверждённого ID и первого непустого текста.</summary>
    public static string DocViewValue(PersonContact contact) =>
        contact.Id + "\u001F" + (string.IsNullOrWhiteSpace(contact.ContactText) ? contact.OtherContact : contact.ContactText);

    private static bool ValidEmail(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Any(char.IsWhiteSpace)) return false;
        return System.Net.Mail.MailAddress.TryCreate(value, out var address) &&
            address.Address == value && address.Host.Contains('.') &&
            address.Host.Split('.').All(label => label.Length is > 0 and <= 63 &&
                !label.StartsWith('-') && !label.EndsWith('-') &&
                label.All(c => char.IsLetterOrDigit(c) || c == '-'));
    }

    private static void Length(ICollection<string> errors, string? value, int maximum, string label)
    {
        if (value?.Length > maximum) errors.Add($"{label}: допустимо не более {maximum} символов.");
    }
}
