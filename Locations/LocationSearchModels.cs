namespace Clayzor.Lib.Entities.Locations;

/// <summary>Строка дерева расположений.</summary>
public sealed class LocationTreeRow
{
    /// <summary>Код расположения.</summary>
    public int Id { get; set; }
    /// <summary>Краткое наименование.</summary>
    public string Text { get; set; } = "";
    /// <summary>Родительский код.</summary>
    public int? ParentId { get; set; }
    /// <summary>Левая граница nested set.</summary>
    public int Left { get; set; }
    /// <summary>Правая граница nested set.</summary>
    public int Right { get; set; }
    /// <summary>Полный путь.</summary>
    public string LocationPath { get; set; } = "";
    /// <summary>Тип рабочего места.</summary>
    public int WorkPlace { get; set; }
    /// <summary>Признак офиса или серверной.</summary>
    public int Office { get; set; }
    /// <summary>Признак закрытия.</summary>
    public bool Closed { get; set; }
    /// <summary>Число работающих сотрудников.</summary>
    public int EmployeeCount { get; set; }
    /// <summary>Рабочее место организовано.</summary>
    public bool OrganizedWorkplace { get; set; }
    /// <summary>Код изменившего сотрудника.</summary>
    public int? ChangedBy { get; set; }
    /// <summary>Имя изменившего сотрудника.</summary>
    public string? ChangedByName { get; set; }
    /// <summary>UTC-дата изменения.</summary>
    public DateTime? ChangedAt { get; set; }
    /// <summary>Есть дочерние расположения.</summary>
    public bool HasChildren { get; set; }
    /// <summary>Узел совпал с фильтром.</summary>
    public bool IsMatch { get; set; }
    /// <summary>С фильтром совпал потомок.</summary>
    public bool HasMatchChildren { get; set; }
}

/// <summary>Полный результат фильтра дерева: число совпадений и ограниченная проекция.</summary>
public sealed record LocationTreeSearch(int Total, IReadOnlyList<LocationTreeRow> Rows);

/// <summary>Карточка выбранного расположения для read-only панели Search.</summary>
public sealed class LocationDetails
{
    /// <summary>Код расположения.</summary>
    public int Id { get; set; }
    /// <summary>Краткое наименование.</summary>
    public string Name { get; set; } = "";
    /// <summary>Полный путь.</summary>
    public string LocationPath { get; set; } = "";
    /// <summary>Родительский код.</summary>
    public int? ParentId { get; set; }
    /// <summary>Левая граница nested set.</summary>
    public int Left { get; set; }
    /// <summary>Правая граница nested set.</summary>
    public int Right { get; set; }
    /// <summary>Тип рабочего места.</summary>
    public int WorkPlace { get; set; }
    /// <summary>Признак офиса или серверной.</summary>
    public int Office { get; set; }
    /// <summary>Признак закрытия.</summary>
    public bool Closed { get; set; }
    /// <summary>Код территории.</summary>
    public int? TerritoryId { get; set; }
    /// <summary>Наименование территории.</summary>
    public string? TerritoryName { get; set; }
    /// <summary>Код изменившего сотрудника.</summary>
    public int? ChangedBy { get; set; }
    /// <summary>Имя изменившего сотрудника.</summary>
    public string? ChangedByName { get; set; }
    /// <summary>UTC-дата изменения.</summary>
    public DateTime? ChangedAt { get; set; }
}

/// <summary>Ближайший принтер и его расположение.</summary>
public sealed class LocationNearestPrinter
{
    /// <summary>Сетевое имя.</summary>
    public string NetworkName { get; set; } = "";
    /// <summary>Код расположения принтера.</summary>
    public int? LocationId { get; set; }
    /// <summary>Путь расположения принтера.</summary>
    public string LocationPath { get; set; } = "";
}

/// <summary>Работающий сотрудник для tooltip узла дерева.</summary>
public sealed class LocationWorkingEmployee
{
    /// <summary>Код сотрудника.</summary>
    public int Id { get; set; }
    /// <summary>Имя сотрудника.</summary>
    public string Name { get; set; } = "";
}

/// <summary>Розетка и её подключения в расположении.</summary>
public sealed class LocationSocketRow
{
    /// <summary>Код розетки.</summary>
    public int Id { get; set; }
    /// <summary>Наименование розетки.</summary>
    public string SocketName { get; set; } = "";
    /// <summary>Розетка работает.</summary>
    public bool IsActive { get; set; }
    /// <summary>Примечание.</summary>
    public string Notes { get; set; } = "";
    /// <summary>Код телефонного номера.</summary>
    public int? PhoneId { get; set; }
    /// <summary>Полный телефонный номер.</summary>
    public string PhoneNumber { get; set; } = "";
    /// <summary>Код сотрудника телефона.</summary>
    public int? PhoneEmployeeId { get; set; }
    /// <summary>Сотрудник телефона.</summary>
    public string PhoneEmployee { get; set; } = "";
    /// <summary>Подключение телефона.</summary>
    public string PhoneConnected { get; set; } = "";
    /// <summary>Код локальной сети.</summary>
    public int? NetworkId { get; set; }
    /// <summary>Сетевое имя и порт.</summary>
    public string NetworkNamePort { get; set; } = "";
    /// <summary>Код сотрудника сети.</summary>
    public int? NetworkEmployeeId { get; set; }
    /// <summary>Сотрудник сети.</summary>
    public string NetworkEmployee { get; set; } = "";
    /// <summary>Подключённое сетевое оборудование.</summary>
    public string NetworkConnected { get; set; } = "";
    /// <summary>Код изменившего.</summary>
    public int? ChangedBy { get; set; }
    /// <summary>Имя изменившего.</summary>
    public string ChangedByName { get; set; } = "";
    /// <summary>UTC-дата изменения.</summary>
    public DateTime? ChangedAt { get; set; }
}

/// <summary>Подключение локальной сети в расположении.</summary>
public sealed class LocationNetworkRow
{
    /// <summary>Код локальной сети.</summary>
    public int Id { get; set; }
    /// <summary>Код оборудования.</summary>
    public int? EquipmentId { get; set; }
    /// <summary>Stack.</summary>
    public string Stack { get; set; } = "";
    /// <summary>Порт.</summary>
    public string Port { get; set; } = "";
    /// <summary>Код розетки.</summary>
    public int? SocketId { get; set; }
    /// <summary>Розетка.</summary>
    public string SocketName { get; set; } = "";
    /// <summary>Подключено.</summary>
    public string Connected { get; set; } = "";
    /// <summary>Примечания.</summary>
    public string Notes { get; set; } = "";
    /// <summary>Код сотрудника.</summary>
    public int? EmployeeId { get; set; }
    /// <summary>Сотрудник.</summary>
    public string Employee { get; set; } = "";
    /// <summary>Код изменившего.</summary>
    public int? ChangedBy { get; set; }
    /// <summary>Имя изменившего.</summary>
    public string ChangedByName { get; set; } = "";
    /// <summary>UTC-дата изменения.</summary>
    public DateTime? ChangedAt { get; set; }
}

/// <summary>Связь строки локальной сети с подключённым оборудованием.</summary>
public sealed class LocationConnectedEquipmentRow
{
    /// <summary>Код строки локальной сети.</summary>
    public int NetworkId { get; set; }
    /// <summary>Код подключённого оборудования.</summary>
    public int EquipmentId { get; set; }
    /// <summary>Сетевое имя в ячейке подключения.</summary>
    public string NetworkName { get; set; } = "";
}

/// <summary>Сотрудник в расположении.</summary>
public sealed class LocationEmployeeRow
{
    /// <summary>Код сотрудника.</summary>
    public int Id { get; set; }
    /// <summary>Сотрудник.</summary>
    public string Employee { get; set; } = "";
    /// <summary>Состояние.</summary>
    public string State { get; set; } = "";
    /// <summary>Принтер по умолчанию.</summary>
    public string DefaultPrinter { get; set; } = "";
    /// <summary>Код расположения принтера.</summary>
    public int? PrinterLocationId { get; set; }
    /// <summary>Путь расположения принтера.</summary>
    public string PrinterLocationPath { get; set; } = "";
}

/// <summary>Оборудование в расположении.</summary>
public sealed class LocationEquipmentRow
{
    /// <summary>Код оборудования.</summary>
    public int Id { get; set; }
    /// <summary>Оборудование.</summary>
    public string Equipment { get; set; } = "";
    /// <summary>Сетевое имя.</summary>
    public string NetworkName { get; set; } = "";
    /// <summary>Примечание в расположении.</summary>
    public string LocationNotes { get; set; } = "";
    /// <summary>Код сотрудника.</summary>
    public int? EmployeeId { get; set; }
    /// <summary>Сотрудник.</summary>
    public string Employee { get; set; } = "";
    /// <summary>Признак ИТ-оборудования.</summary>
    public bool IsIt { get; set; }
}

/// <summary>Лицо, связанное с расположением.</summary>
public sealed class LocationPersonRow
{
    /// <summary>Код лица.</summary>
    public int Id { get; set; }
    /// <summary>Компания.</summary>
    public string Company { get; set; } = "";
}

/// <summary>Одна серверная страница связанного списка.</summary>
public sealed record LocationGridPage<T>(IReadOnlyList<T> Rows, int TotalCount);
