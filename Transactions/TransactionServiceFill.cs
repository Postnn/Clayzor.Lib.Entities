using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Entities.Transactions;

/// <summary>Позиция акта/ТТН с ключами совпадения корректировки.</summary>
public sealed record ServiceLineSource
{
    /// <summary>Код позиции.</summary>
    public int Id { get; init; }
    /// <summary>Ресурс.</summary>
    public int ResourceId { get; init; }
    /// <summary>Количество.</summary>
    public decimal? Quantity { get; init; }
    /// <summary>Всего по позиции.</summary>
    public decimal Total { get; init; }
    /// <summary>Непустой Agent1 отличный от нуля означает агента.</summary>
    public int Agent1 { get; init; }
    /// <summary>Единица измерения.</summary>
    public int? UnitId { get; init; }
    /// <summary>Ставка НДС.</summary>
    public int? VatRateId { get; init; }
    /// <summary>Склад отправителя товара.</summary>
    public int? StoreBeforeId { get; init; }
    /// <summary>Склад получателя товара.</summary>
    public int? StoreAfterId { get; init; }
}

/// <summary>Документ с услугами и применимым договором.</summary>
public sealed record ServiceDocumentSource
{
    /// <summary>Код документа.</summary>
    public int DocumentId { get; init; }
    /// <summary>Дата документа.</summary>
    public DateTime? DocumentDate { get; init; }
    /// <summary>Дата проводки.</summary>
    public DateTime? PostingDate { get; init; }
    /// <summary>Валюта документа.</summary>
    public int? CurrencyId { get; init; }
    /// <summary>Курс УЕ документа.</summary>
    public decimal? Rate { get; init; }
    /// <summary>Исполнитель.</summary>
    public int? PerformerId { get; init; }
    /// <summary>Заказчик.</summary>
    public int? CustomerId { get; init; }
    /// <summary>Проект исполнителя.</summary>
    public int? ProjectBefore { get; init; }
    /// <summary>Проект заказчика.</summary>
    public int? ProjectAfter { get; init; }
    /// <summary>Описание документа.</summary>
    public string Description { get; init; } = "";
    /// <summary>Договор.</summary>
    public int? Contract { get; init; }
    /// <summary>Приложение.</summary>
    public int? Annex { get; init; }
    /// <summary>Договор прочитан и доступен.</summary>
    public bool ContractAvailable { get; init; }
    /// <summary>Договор использует УЕ.</summary>
    public bool ContractUsesUe { get; init; }
    /// <summary>Валюта договора.</summary>
    public int? ContractCurrencyId { get; init; }
    /// <summary>Текущие позиции.</summary>
    public IReadOnlyList<ServiceLineSource> Lines { get; init; } = [];
    /// <summary>Товары ТТН.</summary>
    public IReadOnlyList<ServiceLineSource> Goods { get; init; } = [];
    /// <summary>Товары корректируемого документа.</summary>
    public IReadOnlyList<ServiceLineSource> OriginalGoods { get; init; } = [];
    /// <summary>Позиции корректируемого документа.</summary>
    public IReadOnlyList<ServiceLineSource> OriginalLines { get; init; } = [];
    /// <summary>Включён расчёт разницы с первым совпадением.</summary>
    public bool Correcting { get; init; }
}

public static partial class TransactionFill
{
    /// <summary>Находит первое совпадение по ресурсу, единице и ставке; отсутствие означает ноль.</summary>
    public static decimal CorrectionDifference(ServiceLineSource current, IEnumerable<ServiceLineSource> originals)
    {
        var match = originals.FirstOrDefault(x => x.ResourceId == current.ResourceId && x.UnitId == current.UnitId &&
            x.VatRateId == current.VatRateId);
        return current.Total - (match?.Total ?? 0);
    }

    /// <summary>Блокирует неоднозначный состав корректировки до расчёта и DML.</summary>
    public static void ValidateCorrectionComposition(IReadOnlyList<ServiceLineSource> currentLines,
        IReadOnlyList<ServiceLineSource> originalLines)
    {
        static (int Resource, int? Unit, int? Vat) Key(ServiceLineSource line) =>
            (line.ResourceId, line.UnitId, line.VatRateId);
        if (currentLines.GroupBy(Key).Any(x => x.Count() > 1) || originalLines.GroupBy(Key).Any(x => x.Count() > 1))
            throw new FormatException("Повторяющиеся ключи позиций требуют решения D10; запись отклонена.");
        var currentKeys = currentLines.Select(Key).ToHashSet();
        var originalKeys = originalLines.Select(Key).ToHashSet();
        if (currentKeys.Any(x => !originalKeys.Contains(x)) || originalKeys.Any(x => !currentKeys.Contains(x)))
            throw new FormatException("Новые или исчезнувшие позиции требуют решения D10; запись отклонена.");
        if (currentLines.Any(line => CorrectionDifference(line, originalLines) == 0))
            throw new FormatException("Нулевая разница требует решения D10; запись отклонена.");
    }

    /// <summary>Вычисляет каждую услугу отдельно без промежуточного Save.</summary>
    public static async Task<IReadOnlyList<FinancialTransaction>> BuildServicesAsync(DbManager resources,
        FinancialTransaction current, ServiceDocumentSource source, CancellationToken token = default)
    {
        if (source.Correcting) ValidateCorrectionComposition(source.Lines, source.OriginalLines);
        var rows = new List<FinancialTransaction>();
        foreach (var line in source.Lines)
        {
            var target = current.Clone();
            target.Id = 0;
            target.TypeId = line.Agent1 != 0 ? (int)ТипыТранзакций.Агентские_услуги :
                line.ResourceId == (int)Ресурсы.Агентская_премия ? (int)ТипыТранзакций.Агентская_премия :
                (int)ТипыТранзакций.Реализация;
            target.GroupId = 2;
            target.Date = source.PostingDate ?? source.DocumentDate;
            target.CurrencyId = source.CurrencyId;
            if (source.ContractAvailable)
            {
                if (source.ContractUsesUe) target.CurrencyId = 0;
                if (!target.CurrencyId.HasValue) target.CurrencyId = source.ContractCurrencyId;
            }
            target.PersonBeforeId = source.PerformerId;
            target.PersonAfterId = source.CustomerId;
            target.ProjectBeforeId = source.ProjectBefore;
            target.ProjectAfterId = source.ProjectAfter;
            target.Description = source.Description;
            target.ContractDocumentId = source.Contract;
            target.AnnexDocumentId = source.Annex;
            target.ProofDocumentId = source.DocumentId;
            target.ResourceId = line.ResourceId;
            target.Quantity = line.Quantity;
            target.Amount = source.Correcting ? CorrectionDifference(line, source.OriginalLines) : line.Total;
            target.AmountRub = await ServiceRubAsync(resources, source, target, token);
            rows.Add(target);
        }
        return rows;
    }
}
