using System.ComponentModel.DataAnnotations.Schema;
using Clayzor.Lib.Entities.MedicalTests;

namespace Clayzor.Lib.Entities.Transactions;

/// <summary>Финансовая операция из рабочего представления vwТранзакции.</summary>
[Table("vwТранзакции")]
public sealed class FinancialTransaction : Entity
{
    static FinancialTransaction() => DapperColumnMapper.RegisterColumnMap<FinancialTransaction>();

    /// <summary>Код финансовой операции.</summary>
    [Column(ColumnNames.Id)]
    public override int Id { get; set; }

    /// <summary>Конкретный тип операции; отрицательные коды групп не сохраняются.</summary>
    [Column(ColumnNames.TypeId)]
    public int? TypeId { get; set; }

    /// <summary>Группа выбранного типа по справочнику.</summary>
    [Column(ColumnNames.GroupId)]
    public int? GroupId { get; set; }

    /// <summary>Дата операции.</summary>
    [Column(ColumnNames.Date)]
    public DateTime? Date { get; set; }

    /// <summary>Документ-основание.</summary>
    [Column(ColumnNames.BasisDocumentId)]
    public int? BasisDocumentId { get; set; }

    /// <summary>Подтверждающий документ.</summary>
    [Column(ColumnNames.ProofDocumentId)]
    public int? ProofDocumentId { get; set; }

    /// <summary>Договор.</summary>
    [Column(ColumnNames.ContractDocumentId)]
    public int? ContractDocumentId { get; set; }

    /// <summary>Приложение к договору.</summary>
    [Column(ColumnNames.AnnexDocumentId)]
    public int? AnnexDocumentId { get; set; }

    /// <summary>Скрытый счёт-фактура; редактор сохраняет исходное значение.</summary>
    [Column(ColumnNames.InvoiceDocumentId)]
    public int? InvoiceDocumentId { get; set; }

    /// <summary>Скрытый хранитель ДО; отдельная ручная запись не изменяет связь.</summary>
    [Column(ColumnNames.KeeperBeforeId)]
    public int? KeeperBeforeId { get; set; }

    /// <summary>Скрытый хранитель ПОСЛЕ; отдельная ручная запись не изменяет связь.</summary>
    [Column(ColumnNames.KeeperAfterId)]
    public int? KeeperAfterId { get; set; }

    /// <summary>Лицо до операции.</summary>
    [Column(ColumnNames.PersonBeforeId)]
    public int? PersonBeforeId { get; set; }

    /// <summary>Лицо после операции.</summary>
    [Column(ColumnNames.PersonAfterId)]
    public int? PersonAfterId { get; set; }

    /// <summary>Склад до операции.</summary>
    [Column(ColumnNames.StoreBeforeId)]
    public int? StoreBeforeId { get; set; }

    /// <summary>Склад после операции.</summary>
    [Column(ColumnNames.StoreAfterId)]
    public int? StoreAfterId { get; set; }

    /// <summary>Бизнес-проект до операции.</summary>
    [Column(ColumnNames.ProjectBeforeId)]
    public int? ProjectBeforeId { get; set; }

    /// <summary>Бизнес-проект после операции.</summary>
    [Column(ColumnNames.ProjectAfterId)]
    public int? ProjectAfterId { get; set; }

    /// <summary>Рублёвая сумма.</summary>
    [Column(ColumnNames.AmountRub)]
    public decimal? AmountRub { get; set; }

    /// <summary>Код валюты; 0 — УЕ.</summary>
    [Column(ColumnNames.CurrencyId)]
    public int? CurrencyId { get; set; }

    /// <summary>Сумма в валюте операции.</summary>
    [Column(ColumnNames.Amount)]
    public decimal? Amount { get; set; }

    /// <summary>Ресурс операции.</summary>
    [Column(ColumnNames.ResourceId)]
    public int? ResourceId { get; set; }

    /// <summary>Количество ресурса.</summary>
    [Column(ColumnNames.Quantity)]
    public decimal? Quantity { get; set; }

    /// <summary>Назначение операции, до 300 символов.</summary>
    [Column(ColumnNames.Description)]
    public string Description { get; set; } = "";

    /// <summary>Сотрудник, изменивший запись.</summary>
    [Column(ColumnNames.ChangedBy)]
    public int? ChangedBy { get; set; }

    /// <summary>Метка изменения в UTC и версия для конкурентной записи.</summary>
    [Column(ColumnNames.ChangedAt)]
    public DateTime? ChangedAt { get; set; }

    /// <inheritdoc />
    protected override string SelectSql => SQLQueries.SELECT_ФинансовыеОперации;

    /// <inheritdoc />
    protected override string InsertSql => throw new NotSupportedException("Создание выполняет координатор с проверкой прав.");

    /// <inheritdoc />
    protected override string UpdateSql => throw new NotSupportedException("Изменение выполняет координатор с проверкой версии.");

    /// <inheritdoc />
    protected override string DeleteSql => throw new NotSupportedException("Удаление выполняет координатор с проверкой версии.");

    /// <summary>Создаёт независимый снимок для редактора.</summary>
    public FinancialTransaction Clone() => (FinancialTransaction)MemberwiseClone();
}
