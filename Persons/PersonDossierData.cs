using System.ComponentModel.DataAnnotations.Schema;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.MedicalTests;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Описание секции досье из ПунктыМенюЛиц.</summary>
public sealed class PersonDossierSection
{
    /// <summary>Код секции.</summary>
    public int Id { get; set; }
    /// <summary>Вид лица.</summary>
    public int PersonType { get; set; }
    /// <summary>Имя представления.</summary>
    public string? ViewName { get; set; }
    /// <summary>Команда редактирования списка.</summary>
    public string? ListEditCommand { get; set; }
    /// <summary>Заголовок секции.</summary>
    public string Caption { get; set; } = "";
    /// <summary>Минимальный уровень для проверенного лица.</summary>
    public int MinLevelChecked { get; set; }
    /// <summary>Минимальный уровень для непроверенного лица.</summary>
    public int MinLevelNotChecked { get; set; }
    /// <summary>Ключ локализации заголовка.</summary>
    public string? CaptionKey { get; set; }
    /// <summary>Иконка секции.</summary>
    public string? Image { get; set; }
    /// <summary>Адрес формы.</summary>
    public string? FormUrl { get; set; }
    /// <summary>Параметры формы.</summary>
    public string? UrlParameters { get; set; }
    /// <summary>Редактор секции.</summary>
    public string? EditForm { get; set; }
}

/// <summary>Строка контекста досье.</summary>
public sealed class PersonDossierContextRow
{
    /// <summary>Код строки.</summary>
    [Column("Код")] public int Id { get; set; }
    /// <summary>Подпись строки.</summary>
    [Column("Надпись")] public string Caption { get; set; } = "";
    /// <summary>Значение поля.</summary>
    [Column("Поле")] public string Field { get; set; } = "";
    /// <summary>Код секции.</summary>
    [Column("КодВкладки")] public int TabId { get; set; }
    /// <summary>Код связи.</summary>
    [Column("Ссылка")] public int Link { get; set; }
    /// <summary>Текст связи.</summary>
    [Column("ТекстСсылки")] public string? LinkText { get; set; }
    /// <summary>Порядок внутри секции.</summary>
    [Column("Порядок")] public int Order { get; set; }
    /// <summary>Дополнительная сортировка.</summary>
    [Column("Sort")] public double Sort { get; set; }
    /// <summary>Порядок секции.</summary>
    [Column("Sprt")] public double Sprt { get; set; }
    /// <summary>Сотрудник последнего изменения.</summary>
    [Column("Изменил")] public string? ChangedByName { get; set; }
    /// <summary>Код сотрудника последнего изменения.</summary>
    [Column("КодСотрудникаКтоИзменил")] public int? ChangedBy { get; set; }
    /// <summary>Дата последнего изменения в UTC.</summary>
    [Column("Изменено")] public DateTime? ChangedAt { get; set; }
    /// <summary>Иконка строки.</summary>
    [Column("Icon")] public string? Icon { get; set; }
}

/// <summary>Независимые данные одной секции.</summary>
public sealed record PersonDossierSectionData(PersonDossierSection Definition, IReadOnlyList<PersonDossierContextRow> Rows,
    ContactActualSnapshot? ActualContact = null);

/// <summary>Согласованный снимок секций лица и его прав.</summary>
public sealed record PersonDossierSnapshot(int PersonId, int DateOld, PersonAccessSnapshot Access,
    IReadOnlyList<PersonDossierSectionData> Sections, bool Found = true)
{
    internal bool BusinessProject { get; init; }
}

/// <summary>Загружает секции досье без общего кэша пользователей.</summary>
public static class PersonDossierData
{
    static PersonDossierData()
    {
        DapperColumnMapper.RegisterColumnMap<PersonDossierContextRow>();
        DapperColumnMapper.RegisterColumnMap<PersonDossierSection>();
    }

    /// <summary>Читает все секции либо одну с версией 1 и режимом DateOld 0/1/2.</summary>
    public static async Task<PersonDossierSnapshot> ReadAsync(DbManager persons, int personId, int personType,
        int dateOld, int? sectionId = null, CancellationToken cancellationToken = default)
    {
        if (dateOld is < 0 or > 2) throw new ArgumentOutOfRangeException(nameof(dateOld));
        var (access, project) = await PersonAccessData.ReadDossierAccessAsync(persons, personId, cancellationToken);
        if (access is null)
            return new(personId, dateOld, new(personId, PersonAccessLevel.None, false), [], false);
        if (access.Level == PersonAccessLevel.None) return new(personId, dateOld, access, []);
        var definitions = (await persons.QueryRequiredAsync<PersonDossierSection>(SQLQueries.SELECT_PersonDossierSections,
                new { PersonType = personType }, cancellationToken))
            .Where(item => !sectionId.HasValue || item.Id == sectionId.Value)
            .OrderBy(item => item.Id is 5 or 6 ? item.Id + 4 : item.Id is > 6 and < 11 ? item.Id - 2 : item.Id)
            .ThenBy(item => item.Id).ToArray();
        if (definitions.Length == 0) return new(personId, dateOld, access, []) { BusinessProject = project };
        var linkedTabs = new[] { (int)ПунктыМенюЛиц.Работники, (int)ПунктыМенюЛиц.Места_работы };
        var rows = (await persons.QueryRequiredStoredProcAsync<PersonDossierContextRow>(SQLQueries.SP_PersonDossierContext,
            new { КодЛица = personId, Версия = (byte)1, DateOld = (byte)dateOld },
            cancellationToken)).OrderBy(item => item.Order).ThenBy(item => item.Id).ToArray();
        var actual = definitions.Any(definition => definition.ViewName == "Contacts")
            ? await ContactActualData.ReadAsync(persons, personId, cancellationToken) : null;
        return new(personId, dateOld, access, definitions.Select(definition => new PersonDossierSectionData(
            definition, rows.Where(row => row.TabId == definition.Id ||
                definition.ViewName == "LinksEmpls" && linkedTabs.Contains(row.TabId)).ToArray(),
            definition.ViewName == "Contacts" ? actual : null)).ToArray()) { BusinessProject = project };
    }
}
