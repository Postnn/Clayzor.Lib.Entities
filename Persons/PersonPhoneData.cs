using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Редактируемые части телефона; все номера и добавочные остаются строками.</summary>
public sealed record PersonPhoneParts(string CountryCode, string CityCode, string Number)
{
    /// <summary>Добавочный номер.</summary>
    public string Extension { get; init; } = "";
    /// <summary>Корпоративный номер, не передаваемый в INSERT.</summary>
    public string Corporative { get; init; } = "";
    /// <summary>Направление из справочника.</summary>
    public string Direction { get; init; } = "";
}

/// <summary>Территориальная запись телефонного кода.</summary>
public sealed record PersonPhoneArea
{
    /// <summary>Направление.</summary>
    public string Direction { get; init; } = "";
    /// <summary>Код страны.</summary>
    public string CountryCode { get; init; } = "";
    /// <summary>Код города.</summary>
    public string CityCode { get; init; } = "";
    /// <summary>Число цифр кода города.</summary>
    public int? CityCodeLength { get; init; }
    /// <summary>Название территории.</summary>
    public string TerritoryName { get; init; } = "";
}

/// <summary>Проверяемый разбор телефона и кодов территорий.</summary>
public static class PersonPhoneData
{
    /// <summary>Разбирает 810, 00, + и локальный номер без преобразования в число.</summary>
    public static async Task<PersonPhoneParts> NormalizeAsync(DbManager db, PersonPhoneParts input,
        CancellationToken cancellationToken = default)
    {
        var countryEmpty = string.IsNullOrWhiteSpace(input.CountryCode);
        var cityEmpty = string.IsNullOrWhiteSpace(input.CityCode);
        var raw = input.CountryCode + input.CityCode + input.Number;
        var number = new string(raw.Where(char.IsDigit).ToArray());
        if (countryEmpty && cityEmpty)
        {
            if (raw.TrimStart().StartsWith("810", StringComparison.Ordinal)) number = number[3..];
            else if (raw.TrimStart().StartsWith("00", StringComparison.Ordinal)) number = number[2..];
        }
        if (number.Length == 0) return input with { Number = "", Direction = "" };
        if (countryEmpty && !cityEmpty)
        {
            var existingCity = new string(input.CityCode.Where(char.IsDigit).ToArray());
            var localNumber = new string(input.Number.Where(char.IsDigit).ToArray());
            if (existingCity.Length > 0 && localNumber.StartsWith(existingCity, StringComparison.Ordinal))
                localNumber = localNumber[existingCity.Length..];
            return input with { Number = localNumber };
        }
        var area = (await db.QueryRequiredAsync<PersonPhoneArea>(SQLQueries.SELECT_PersonPhoneArea,
            new { Phone = number }, cancellationToken)).FirstOrDefault();
        if (area is null)
        {
            if (countryEmpty) return input with { Number = number, Direction = "" };
            var localNumber = new string(input.Number.Where(char.IsDigit).ToArray());
            return input with { Number = localNumber, Direction = "" };
        }
        var withoutCountry = number.StartsWith(area.CountryCode, StringComparison.Ordinal)
            ? number[area.CountryCode.Length..] : number;
        var cityLength = Math.Min(area.CityCodeLength ?? area.CityCode.Length, withoutCountry.Length);
        var city = withoutCountry[..cityLength];
        var local = withoutCountry[cityLength..];
        return input with
        {
            CountryCode = area.CountryCode, CityCode = city, Number = local,
            Direction = area.Direction ?? ""
        };
    }

    /// <summary>Получает код явно выбранной страны или города.</summary>
    public static async Task<string> GetPhoneCodeAsync(DbManager db, int areaId, bool full,
        CancellationToken cancellationToken = default)
    {
        if (areaId <= 0) return "";
        return (await db.QueryRequiredAsync<string>(SQLQueries.SELECT_PersonPhoneCode,
            new { AreaId = areaId, Full = full ? 1 : 0 }, cancellationToken)).FirstOrDefault() ?? "";
    }

    /// <summary>Проверяет эффективные лимиты 6/6/40/10 и обязательные код страны и номер.</summary>
    public static IReadOnlyList<string> Validate(PersonPhoneParts parts)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(parts.CountryCode)) errors.Add("Укажите код страны.");
        if (parts.CountryCode.Length > 6) errors.Add("Код страны: допустимо не более 6 символов.");
        if (parts.CityCode.Length > 6) errors.Add("Код города: допустимо не более 6 символов.");
        if (string.IsNullOrWhiteSpace(parts.Number)) errors.Add("Укажите местный номер.");
        if (parts.Number.Length > 40) errors.Add("Номер: допустимо не более 40 символов.");
        if (parts.Extension.Length > 10) errors.Add("Добавочный: допустимо не более 10 символов.");
        return errors;
    }
}

/// <summary>Поколение одной нормализации телефона.</summary>
public sealed record PersonPhoneNormalizationRequest(long Version, PersonPhoneParts Parts);

/// <summary>Отклоняет устаревшие стадии нормализации и сохраняет последний добавочный ввод.</summary>
public sealed class PersonPhoneNormalizationSession
{
    private long _version;
    private PersonPhoneParts _current = new("", "", "");

    /// <summary>Текущий ввод доступен для быстрой проверки перед записью.</summary>
    public PersonPhoneParts Current => _current;

    /// <summary>Фиксирует новый ввод и инвалидирует прежние стадии.</summary>
    public PersonPhoneNormalizationRequest Begin(PersonPhoneParts parts)
    {
        _current = parts;
        return new(++_version, parts);
    }

    /// <summary>Применяет результат только к тому же поколению; добавочный и корпоративный номер берутся из последнего ввода.</summary>
    public PersonPhoneParts? Apply(PersonPhoneNormalizationRequest request, PersonPhoneParts normalized)
    {
        if (request.Version != _version) return null;
        _current = normalized with { Extension = _current.Extension, Corporative = _current.Corporative };
        return _current;
    }

    /// <summary>Запись разрешена после завершения актуальной нормализации.</summary>
    public bool CanSave(long completedVersion) => completedVersion == _version;
}
