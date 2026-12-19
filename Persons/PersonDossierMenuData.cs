using System.ComponentModel.DataAnnotations.Schema;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.MedicalTests;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Динамический пункт меню досье.</summary>
public sealed class PersonMenuItem
{
    /// <summary>Код пункта.</summary>
    [Column("КодПунктаМенюЛиц")] public int Id { get; set; }
    /// <summary>Подпись.</summary>
    [Column("Название")] public string Caption { get; set; } = "";
    /// <summary>Ключ локализации.</summary>
    [Column("ПунктМенюKey")] public string? CaptionKey { get; set; }
    /// <summary>Иконка.</summary>
    [Column("Рисунок")] public string? Image { get; set; }
    /// <summary>Диалоговая форма.</summary>
    [Column("dialogForm")] public string? DialogForm { get; set; }
    /// <summary>Заголовок окна.</summary>
    [Column("title")] public string? Title { get; set; }
    /// <summary>Признак редактирования параметров.</summary>
    [Column("paramEdit")] public byte ParamEdit { get; set; }
    /// <summary>Код типа связи.</summary>
    [Column("КодТипаСвязейЛиц")] public int PersonLinkId { get; set; }
    /// <summary>Тип URL.</summary>
    [Column("ТипURL")] public byte UrlType { get; set; }
    /// <summary>Признак разделителя.</summary>
    [Column("Разделитель")] public byte Separator { get; set; }
    /// <summary>Вид родительского лица.</summary>
    [Column("ТипЛицаРодителя")] public byte ParentPersonType { get; set; }
    /// <summary>Вид дочернего лица.</summary>
    [Column("ТипЛицаПотомка")] public byte ChildPersonType { get; set; }
    /// <summary>Адрес формы или ссылка на URI_.</summary>
    [Column("URLФормы")] public string? FormUrl { get; set; }
    /// <summary>Параметры URL.</summary>
    [Column("URLПараметры")] public string? UrlParameters { get; set; }
    /// <summary>Список разрешённых ролей через запятую.</summary>
    [Column("Доступ_Роли")] public string? RolesAccess { get; set; }
}

/// <summary>Читает и фильтрует меню досье без изменения коллекции во время обхода.</summary>
public static class PersonDossierMenuData
{
    static PersonDossierMenuData() => DapperColumnMapper.RegisterColumnMap<PersonMenuItem>();

    /// <summary>Возвращает пункты, доступные хотя бы одной роли CurrentUser.</summary>
    public static async Task<IReadOnlyList<PersonMenuItem>> ReadAsync(DbManager persons, int personId,
        int personType, Employee currentUser, CancellationToken cancellationToken = default)
    {
        var rows = await persons.QueryRequiredStoredProcAsync<PersonMenuItem>(SQLQueries.SP_PersonDossierMenu,
            new { КодЛица = personId, ТипЛица = personType }, cancellationToken);
        return rows.Where(item => Allows(item, currentUser, personId)).OrderBy(item => item.Id).ToArray();
    }

    /// <summary>Проверяет пункт по ролям в глобальной области или для текущего лица.</summary>
    public static bool Allows(PersonMenuItem item, Employee currentUser, int personId)
    {
        var roles = item.RolesAccess;
        if (string.IsNullOrWhiteSpace(roles)) return true;
        var values = roles.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (values.Length == 0 || values.Any(value => !int.TryParse(value, out var id) || id <= 0)) return false;
        return PersonAccessPolicy.HasMenuRole(currentUser,
            values.Select(value => int.Parse(value, System.Globalization.CultureInfo.InvariantCulture)), personId);
    }
}
