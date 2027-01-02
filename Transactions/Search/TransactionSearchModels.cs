using System.ComponentModel.DataAnnotations.Schema;
using System.Globalization;
using Clayzor.Lib.Entities.MedicalTests;

namespace Clayzor.Lib.Entities.Transactions;

/// <summary>Строка серверного поиска финансовых операций.</summary>
public sealed class TransactionSearchRow : Entity
{
    static TransactionSearchRow() => DapperColumnMapper.RegisterColumnMap<TransactionSearchRow>();

    /// <summary>Код операции.</summary>
    [Column(ColumnNames.Id)] public override int Id { get; set; }
    /// <summary>Дата операции.</summary>
    [Column(ColumnNames.Date)] public DateTime? Date { get; set; }
    /// <summary>Метка изменения UTC.</summary>
    [Column(ColumnNames.ChangedAt)] public DateTime? ChangedAt { get; set; }
    /// <summary>Сумма в валюте.</summary>
    [Column(ColumnNames.Amount)] public decimal? Amount { get; set; }
    /// <summary>Рублёвая сумма.</summary>
    [Column(ColumnNames.AmountRub)] public decimal? AmountRub { get; set; }
    /// <summary>Код валюты; 0 — УЕ.</summary>
    [Column(ColumnNames.CurrencyId)] public int? CurrencyId { get; set; }
    /// <summary>Тип операции.</summary>
    [Column(ColumnNames.TypeId)] public int? TypeId { get; set; }
    /// <summary>Группа типа.</summary>
    [Column(ColumnNames.GroupId)] public int? GroupId { get; set; }
    /// <summary>Лицо ДО.</summary>
    [Column(ColumnNames.PersonBeforeId)] public int? PersonBeforeId { get; set; }
    /// <summary>Лицо ПОСЛЕ.</summary>
    [Column(ColumnNames.PersonAfterId)] public int? PersonAfterId { get; set; }
    /// <summary>Распорядитель счёта ДО.</summary>
    public int? ManagerBeforeId { get; set; }
    /// <summary>Распорядитель счёта ПОСЛЕ.</summary>
    public int? ManagerAfterId { get; set; }
    /// <summary>Проект ДО.</summary>
    [Column(ColumnNames.ProjectBeforeId)] public int? ProjectBeforeId { get; set; }
    /// <summary>Проект ПОСЛЕ.</summary>
    [Column(ColumnNames.ProjectAfterId)] public int? ProjectAfterId { get; set; }
    /// <summary>Основание.</summary>
    [Column(ColumnNames.BasisDocumentId)] public int? BasisDocumentId { get; set; }
    /// <summary>Подтверждение.</summary>
    [Column(ColumnNames.ProofDocumentId)] public int? ProofDocumentId { get; set; }
    /// <summary>Договор.</summary>
    [Column(ColumnNames.ContractDocumentId)] public int? ContractDocumentId { get; set; }
    /// <summary>Приложение.</summary>
    [Column(ColumnNames.AnnexDocumentId)] public int? AnnexDocumentId { get; set; }
    /// <summary>Склад ДО.</summary>
    [Column(ColumnNames.StoreBeforeId)] public int? StoreBeforeId { get; set; }
    /// <summary>Склад ПОСЛЕ.</summary>
    [Column(ColumnNames.StoreAfterId)] public int? StoreAfterId { get; set; }
    /// <summary>Изменивший сотрудник.</summary>
    [Column(ColumnNames.ChangedBy)] public int? ChangedBy { get; set; }
    /// <summary>Назначение.</summary>
    [Column(ColumnNames.Description)] public string Description { get; set; } = "";
    /// <summary>Доступный тип подтверждения либо NULL.</summary>
    public int? ProofTypeId { get; set; }
    /// <summary>Банковский признак прямого лица ДО.</summary>
    public bool? BankBefore { get; set; }
    /// <summary>Банковский признак прямого лица ПОСЛЕ.</summary>
    public bool? BankAfter { get; set; }
    /// <summary>Валютный контроль ДО; NULL — неизвестно.</summary>
    public bool? ResidentBefore { get; set; }
    /// <summary>Валютный контроль ПОСЛЕ; NULL — неизвестно.</summary>
    public bool? ResidentAfter { get; set; }
    /// <summary>Отображаемое лицо ДО.</summary>
    public string PersonBeforeName { get; set; } = "";
    /// <summary>Отображаемое лицо ПОСЛЕ.</summary>
    public string PersonAfterName { get; set; } = "";
    /// <summary>Отображаемый проект ДО.</summary>
    public string ProjectBeforeName { get; set; } = "";
    /// <summary>Отображаемый проект ПОСЛЕ.</summary>
    public string ProjectAfterName { get; set; } = "";
    /// <summary>Отображаемый склад ДО.</summary>
    public string StoreBeforeName { get; set; } = "";
    /// <summary>Отображаемый склад ПОСЛЕ.</summary>
    public string StoreAfterName { get; set; } = "";
    /// <summary>Единица валюты или ресурса.</summary>
    public string Unit { get; set; } = "";
    /// <summary>Номер подтверждения.</summary>
    public string ProofDocumentNumber { get; set; } = "";
    /// <summary>Подпись основания.</summary>
    public string BasisDocumentText { get; set; } = "";
    /// <summary>Подпись подтверждения.</summary>
    public string ProofDocumentText { get; set; } = "";
    /// <summary>Подпись договора.</summary>
    public string ContractDocumentText { get; set; } = "";
    /// <summary>Подпись приложения.</summary>
    public string AnnexDocumentText { get; set; } = "";

    /// <summary>Создаёт независимую копию строки для безопасной выгрузки.</summary>
    public TransactionSearchRow Clone() => (TransactionSearchRow)MemberwiseClone();

    /// <inheritdoc />
    protected override string SelectSql => throw new NotSupportedException();
    /// <inheritdoc />
    protected override string InsertSql => throw new NotSupportedException();
    /// <inheritdoc />
    protected override string UpdateSql => throw new NotSupportedException();
    /// <inheritdoc />
    protected override string DeleteSql => throw new NotSupportedException();
}

/// <summary>Поля, доступные серверному фильтру операций.</summary>
public enum TransactionFilterField
{
    /// <summary>Код операции.</summary>
    Id,
    /// <summary>Дата операции.</summary>
    Date,
    /// <summary>Дата изменения.</summary>
    ChangedAt,
    /// <summary>Сумма.</summary>
    Amount,
    /// <summary>Рублёвая сумма.</summary>
    AmountRub,
    /// <summary>Валюта.</summary>
    CurrencyId,
    /// <summary>Тип.</summary>
    TypeId,
    /// <summary>Группа типа.</summary>
    GroupId,
    /// <summary>Изменивший сотрудник.</summary>
    ChangedBy,
    /// <summary>Склад ДО.</summary>
    StoreBeforeId,
    /// <summary>Склад ПОСЛЕ.</summary>
    StoreAfterId,
    /// <summary>Лицо ДО.</summary>
    PersonBeforeId,
    /// <summary>Лицо ПОСЛЕ.</summary>
    PersonAfterId,
    /// <summary>Распорядитель ДО.</summary>
    ManagerBeforeId,
    /// <summary>Распорядитель ПОСЛЕ.</summary>
    ManagerAfterId,
    /// <summary>Проект ДО.</summary>
    ProjectBeforeId,
    /// <summary>Проект ПОСЛЕ.</summary>
    ProjectAfterId,
    /// <summary>Основание.</summary>
    BasisDocumentId,
    /// <summary>Подтверждение.</summary>
    ProofDocumentId,
    /// <summary>Договор.</summary>
    ContractDocumentId,
    /// <summary>Приложение.</summary>
    AnnexDocumentId,
    /// <summary>Тип подтверждения.</summary>
    ProofTypeId,
    /// <summary>Назначение.</summary>
    Description,
    /// <summary>Банк ДО.</summary>
    BankBefore,
    /// <summary>Банк ПОСЛЕ.</summary>
    BankAfter,
    /// <summary>Валютный контроль ДО.</summary>
    ResidentBefore,
    /// <summary>Валютный контроль ПОСЛЕ.</summary>
    ResidentAfter,
    /// <summary>Имя лица ДО для сортировки.</summary>
    PersonBeforeName,
    /// <summary>Имя лица ПОСЛЕ для сортировки.</summary>
    PersonAfterName,
    /// <summary>Название проекта ДО для сортировки.</summary>
    ProjectBeforeName,
    /// <summary>Название проекта ПОСЛЕ для сортировки.</summary>
    ProjectAfterName,
    /// <summary>Название склада ДО для сортировки.</summary>
    StoreBeforeName,
    /// <summary>Название склада ПОСЛЕ для сортировки.</summary>
    StoreAfterName,
    /// <summary>Номер подтверждения для сортировки.</summary>
    ProofDocumentNumber
}

/// <summary>Операторы серверного фильтра.</summary>
public enum TransactionFilterOperator
{
    /// <summary>Равно.</summary>
    Equals,
    /// <summary>Не равно.</summary>
    NotEquals,
    /// <summary>Пустой ключ.</summary>
    IsNull,
    /// <summary>Непустой ключ.</summary>
    IsNotNull,
    /// <summary>Больше или равно.</summary>
    GreaterThanOrEqual,
    /// <summary>Меньше или равно.</summary>
    LessThanOrEqual,
    /// <summary>Меньше.</summary>
    LessThan,
    /// <summary>Содержит.</summary>
    Contains,
    /// <summary>Больше.</summary>
    GreaterThan,
    /// <summary>Не содержит.</summary>
    NotContains,
    /// <summary>Начинается с.</summary>
    StartsWith,
    /// <summary>Не начинается с.</summary>
    NotStartsWith,
    /// <summary>Заканчивается на.</summary>
    EndsWith,
    /// <summary>Не заканчивается на.</summary>
    NotEndsWith,
    /// <summary>Пустой или NULL текст.</summary>
    IsEmpty,
    /// <summary>Непустой текст.</summary>
    IsNotEmpty
}

/// <summary>Связка дерева условий.</summary>
public enum TransactionFilterLogic
{
    /// <summary>Все условия.</summary>
    And,
    /// <summary>Хотя бы одно условие.</summary>
    Or
}

/// <summary>Один лист сравнения или списка значений.</summary>
public sealed record TransactionFilterLeaf(TransactionFilterField Field, TransactionFilterOperator Operator, object? Value)
{
    /// <summary>Значения IN/NOT IN; пустой список не является активным условием.</summary>
    public IReadOnlyList<object> Values { get; init; } = [];
    /// <summary>Инверсия списка значений.</summary>
    public bool Negate { get; init; }
}

/// <summary>Специальные условия без эквивалентной скалярной колонки.</summary>
public enum TransactionSpecialKind
{
    /// <summary>Подпись основания сотрудником или за него.</summary>
    BasisSigned,
    /// <summary>Карточка физлица ДО без ОПФ.</summary>
    PhysicalBefore,
    /// <summary>Карточка физлица ПОСЛЕ без ОПФ.</summary>
    PhysicalAfter,
    /// <summary>Проект с учётом иерархии.</summary>
    Project,
    /// <summary>Сравнение проектов ДО и ПОСЛЕ.</summary>
    DifferentProjects,
    /// <summary>Перекрёстная инверсия проектов CPMode=1.</summary>
    CrossProjects
}

/// <summary>Параметр проекта с модификаторами N и C.</summary>
public sealed record TransactionProjectSpec(int? Id, bool IncludeChildren = false, bool Negate = false)
{
    /// <summary>Инвертирует условие для CPMode=1.</summary>
    public TransactionProjectSpec Invert() => this with { Negate = !Negate };
}

/// <summary>Предметный узел фильтра.</summary>
public sealed record TransactionSpecialNode(TransactionSpecialKind Kind)
{
    /// <summary>Сотрудник для проверки подписи.</summary>
    public int EmployeeId { get; init; }
    /// <summary>Сторона проекта: false — ДО, true — ПОСЛЕ.</summary>
    public bool After { get; init; }
    /// <summary>Проект и модификаторы.</summary>
    public TransactionProjectSpec? Project { get; init; }
    /// <summary>Пара проектов CPMode.</summary>
    public TransactionProjectSpec? OtherProject { get; init; }
}

/// <summary>Узел дерева фильтра операций.</summary>
public abstract record TransactionFilterNode
{
    /// <summary>Группа условий.</summary>
    public sealed record Group(TransactionFilterLogic Logic, IReadOnlyList<TransactionFilterNode> Nodes) : TransactionFilterNode;
    /// <summary>Обычный лист.</summary>
    public sealed record Leaf(TransactionFilterLeaf Condition) : TransactionFilterNode;
    /// <summary>Предметный лист.</summary>
    public sealed record Special(TransactionSpecialNode Condition) : TransactionFilterNode;
}

/// <summary>Факты, необходимые для вычисления специальных условий на фикстуре.</summary>
public sealed class TransactionFilterContext
{
    /// <summary>Подписи вида документ, сотрудник, сотрудник ЗА.</summary>
    public ISet<(int DocumentId, int EmployeeId, int? ForEmployeeId)> SignedByOrFor { get; init; } =
        new HashSet<(int, int, int?)>();
    /// <summary>Актуальные поддеревья проектов, включая сам узел.</summary>
    public IReadOnlyDictionary<int, ISet<int>> Subtrees { get; init; } = new Dictionary<int, ISet<int>>();
    /// <summary>ОПФ карточек физлиц; NULL и 0 удовлетворяют l1/l2.</summary>
    public IReadOnlyDictionary<int, IReadOnlyCollection<int?>> PhysicalOpf { get; init; } =
        new Dictionary<int, IReadOnlyCollection<int?>>();
}

/// <summary>Результат применения фильтра к одной проекции.</summary>
public sealed record TransactionFilterResult
{
    /// <summary>Отобранные строки по убыванию кода.</summary>
    public IReadOnlyList<TransactionSearchRow> Rows { get; init; } = [];
    /// <summary>ID в порядке выдачи.</summary>
    public IReadOnlyList<int> Ids => Rows.Select(x => x.Id).ToArray();
    /// <summary>Число операций.</summary>
    public int Count => Rows.Count;
    /// <summary>Суммы по коду валюты в инвариантном представлении.</summary>
    public IReadOnlyDictionary<string, string> Sums => Rows.Where(x => x.Amount.HasValue)
        .GroupBy(x => x.CurrencyId?.ToString(CultureInfo.InvariantCulture) ?? "")
        .ToDictionary(x => x.Key, x => x.Sum(y => y.Amount!.Value).ToString(CultureInfo.InvariantCulture));
}

/// <summary>Разрешённая сортировка серверной выдачи.</summary>
public sealed record TransactionSort(TransactionFilterField Field, bool Descending);

/// <summary>Итог по одному коду валюты за весь отбор.</summary>
public sealed record TransactionCurrencyTotal
{
    /// <summary>Код валюты; NULL отдельно от УЕ=0.</summary>
    public int? CurrencyId { get; init; }
    /// <summary>Сумма в валюте.</summary>
    public decimal Amount { get; init; }
    /// <summary>Рублёвая сумма.</summary>
    public decimal AmountRub { get; init; }
}

/// <summary>Агрегат одной группы серверной выдачи.</summary>
public sealed record TransactionGroupAggregate
{
    /// <summary>Типизированные ключи по уровням.</summary>
    public IReadOnlyList<object?> Keys { get; init; } = [];
    /// <summary>Число операций в группе.</summary>
    public int Count { get; init; }
    /// <summary>Сумма в валюте.</summary>
    public decimal Amount { get; init; }
    /// <summary>Рублёвая сумма.</summary>
    public decimal AmountRub { get; init; }
}

/// <summary>Одна серверная страница, число операций и итоги.</summary>
public sealed record TransactionSearchPage
{
    /// <summary>Строки текущей страницы.</summary>
    public IReadOnlyList<TransactionSearchRow> Rows { get; init; } = [];
    /// <summary>Число операций до пагинации.</summary>
    public int Total { get; init; }
    /// <summary>Итоги по кодам валют.</summary>
    public IReadOnlyList<TransactionCurrencyTotal> Totals { get; init; } = [];
}
