namespace Clayzor.Lib.Entities.Persons;

/// <summary>Уровень доступа текущего сотрудника к лицу из fn_Лица_УровеньДоступа.</summary>
public enum PersonAccessLevel : byte
{
    /// <summary>Нет доступа к просмотру и редактированию.</summary>
    None = 0,

    /// <summary>Доступ на просмотр лица.</summary>
    CanView = 1,

    /// <summary>Ответственный за лицо или его заместитель.</summary>
    ResponsibleForPerson = 2,

    /// <summary>Секретарь.</summary>
    Secretary = 3,

    /// <summary>Администратор лиц или кадровик данного лица.</summary>
    Administrator = 4
}
