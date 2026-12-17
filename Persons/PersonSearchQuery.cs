using System.Globalization;
using Dapper;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Типизированный контракт sp_Лица_Поиск и внешних ограничений.</summary>
public sealed record PersonSearchQuery
{
    /// <summary>Обязательная маска области поиска: 1, 2, 4 или 0.</summary>
    public int WhereSearch { get; init; } = 1;
    /// <summary>Способ поиска: 1 содержит, 2 начинается.</summary>
    public int HowSearch { get; init; } = 1;
    /// <summary>Текст поиска, отдельный от ограничений.</summary>
    public string? Search { get; init; }
    /// <summary>Маска вида лица 1/2/4 или 0.</summary>
    public int? PersonType { get; init; }
    /// <summary>Маска проверенности 1/2/3 или 0.</summary>
    public int? PersonCheck { get; init; }
    /// <summary>Код бизнес-проекта.</summary>
    public int? BusinessProject { get; init; }
    /// <summary>Искать дочерние проекты.</summary>
    public bool SubBusinessProject { get; init; }
    /// <summary>Явный признак всех проектов: 0 и 1 различаются.</summary>
    public int? AllBusinessProject { get; init; }
    /// <summary>ОПФ.</summary>
    public int? LegalForm { get; init; }
    /// <summary>Территория.</summary>
    public int? Area { get; init; }
    /// <summary>Таможенный союз 0/1.</summary>
    public int? CustomsUnion { get; init; }
    /// <summary>Лицо связи.</summary>
    public int? Link { get; init; }
    /// <summary>Направление связи.</summary>
    public int? LinkType { get; init; }
    /// <summary>Дата действия календаря без времени.</summary>
    public DateTime? ValidAt { get; init; }
    /// <summary>Признак рассылки.</summary>
    public int? ForSend { get; init; }
    /// <summary>Расширенный поиск 1–4.</summary>
    public int? AdvancedSearch { get; init; }
    /// <summary>Сотрудник ±1/±2.</summary>
    public int? Employee { get; init; }
    /// <summary>Темы; включённый пустой список означает один пробел.</summary>
    public IReadOnlyList<int>? Themes { get; init; }
    /// <summary>Ответственные; включённый пустой список означает один пробел.</summary>
    public IReadOnlyList<int>? ResponsibleEmployees { get; init; }
    /// <summary>Темы с подчинёнными.</summary>
    public bool SubThemes { get; init; }
    /// <summary>Внешняя блокировка области поиска.</summary>
    public bool WhereSearchLocked { get; init; }
    /// <summary>Внешняя блокировка проекта.</summary>
    public bool ProjectLocked { get; init; }

    /// <summary>Меняет только текст, сохраняя все ограничения.</summary>
    public PersonSearchQuery WithSearchText(string? text) => this with { Search = text };

    /// <summary>Сбрасывает только редактируемые условия.</summary>
    public PersonSearchQuery ResetEditable() => this with
    {
        Search = null, PersonType = null, PersonCheck = null,
        BusinessProject = ProjectLocked ? BusinessProject : null,
        SubBusinessProject = ProjectLocked && SubBusinessProject,
        AllBusinessProject = ProjectLocked ? AllBusinessProject : null,
        LegalForm = null, Area = null, CustomsUnion = null, Link = null, LinkType = null,
        ValidAt = null, ForSend = null, AdvancedSearch = null, Employee = null,
        Themes = null, ResponsibleEmployees = null, SubThemes = false,
        WhereSearch = WhereSearchLocked ? WhereSearch : 1, HowSearch = 1
    };

    /// <summary>Проверяет и создаёт параметры Dapper без закомментированного лимита.</summary>
    public DynamicParameters ToParameters() => ToParameters(null);

    /// <summary>Создаёт параметры с явным ограничением только для конкретного чтения.</summary>
    public DynamicParameters ToParameters(int? personSelectTop)
    {
        if (personSelectTop <= 0) throw new ArgumentOutOfRangeException(nameof(personSelectTop));
        ValidateMask(WhereSearch, 7, nameof(WhereSearch));
        ValidateMask(PersonType, 7, nameof(PersonType));
        ValidateMask(PersonCheck, 3, nameof(PersonCheck));
        if (HowSearch is not (1 or 2)) throw new FormatException("Неверный способ поиска.");
        if (AllBusinessProject is not (null or 0 or 1)) throw new FormatException("Неверный признак всех проектов.");
        if (CustomsUnion is not (null or 0 or 1)) throw new FormatException("Неверный признак таможенного союза.");
        if (LinkType is not (null or 1 or 2 or 21 or 22 or 31 or 32 or 41 or 42))
            throw new FormatException("Неверный тип связи.");
        if (AdvancedSearch is not (null or 1 or 2 or 3 or 4)) throw new FormatException("Неверный расширенный поиск.");
        if (Employee is not (null or -2 or -1 or 1 or 2)) throw new FormatException("Неверный признак сотрудника.");
        if (ForSend is not (null or 0 or 1)) throw new FormatException("Неверный признак рассылки.");
        ValidateIds(Themes, nameof(Themes));
        ValidateIds(ResponsibleEmployees, nameof(ResponsibleEmployees));
        var parameters = new DynamicParameters();
        parameters.Add("Search", Search);
        parameters.Add("PersonWhereSearch", WhereSearch);
        parameters.Add("PersonHowSearch", HowSearch);
        parameters.Add("PersonType", PersonType);
        parameters.Add("PersonBProject", BusinessProject);
        parameters.Add("PersonSubBProject", SubBusinessProject ? 1 : 0);
        parameters.Add("PersonAllBProject", AllBusinessProject);
        parameters.Add("PersonCheck", PersonCheck);
        parameters.Add("PersonOPForma", LegalForm);
        parameters.Add("PersonThemes", List(Themes));
        parameters.Add("PersonUsers", List(ResponsibleEmployees));
        parameters.Add("PersonSubThemes", SubThemes ? 1 : 0);
        parameters.Add("PersonArea", Area);
        parameters.Add("PersonTUnion", CustomsUnion);
        parameters.Add("PersonLink", Link);
        parameters.Add("PersonLinkType", LinkType);
        parameters.Add("PersonLinkValidAt", null);
        parameters.Add("PersonSignType", null);
        parameters.Add("PersonValidAt", ValidAt?.Date);
        parameters.Add("PersonForSend", ForSend);
        parameters.Add("PersonAdvSearch", AdvancedSearch);
        parameters.Add("PersonSelectTop", personSelectTop);
        parameters.Add("PersonEmployee", Employee);
        return parameters;
    }

    /// <summary>Строго разбирает поддерживаемые календарные форматы без учёта текущего дня.</summary>
    public static DateTime? ParseDate(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var formats = new[] { "yyyy-MM-dd", "yyyyMMdd", "dd.MM.yyyy", "dd/MM/yyyy" };
        if (DateTime.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return date.Date;
        throw new FormatException("Неверная календарная дата.");
    }

    private static string? List(IReadOnlyList<int>? ids) => ids == null ? null : ids.Count == 0 ? " " : string.Join(',', ids.Distinct());

    private static void ValidateIds(IReadOnlyList<int>? ids, string name)
    {
        if (ids is null) return;
        if (ids.Any(id => id <= 0)) throw new FormatException($"Неверный код в {name}.");
    }

    private static void ValidateMask(int? value, int allowed, string name)
    {
        if (value.HasValue && (value.Value & ~allowed) != 0) throw new FormatException($"Неизвестная маска {name}.");
    }
}
