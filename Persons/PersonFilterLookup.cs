namespace Clayzor.Lib.Entities.Persons;

/// <summary>Элемент справочника дополнительного фильтра Persons.</summary>
public sealed class PersonFilterLookup : ILookupEntity
{
    /// <summary>Идентификатор записи.</summary>
    public int Id { get; set; }

    /// <summary>Отображаемое название.</summary>
    public string Name { get; set; } = "";

    /// <summary>Вид лица для ОПФ: 1 — юридическое, 2 — физическое.</summary>
    public int? PersonKind { get; set; }
}

/// <summary>Справочник, используемый дополнительным фильтром.</summary>
public enum PersonFilterLookupKind
{
    /// <summary>Бизнес-проект.</summary>
    BusinessProject,
    /// <summary>Страна регистрации.</summary>
    Country,
    /// <summary>Тема лица.</summary>
    Theme,
    /// <summary>Организационно-правовая форма.</summary>
    IncorporationForm
}
