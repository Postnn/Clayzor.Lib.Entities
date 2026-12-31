using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Resources;

namespace Clayzor.Lib.Entities.Transactions;

public static partial class TransactionFill
{
    /// <summary>Вычисляет товары ТТН с пересчётом в основную единицу ресурса.</summary>
    public static async Task<IReadOnlyList<FinancialTransaction>> BuildGoodsAsync(DbManager resources,
        FinancialTransaction current, ServiceDocumentSource source, CancellationToken token = default)
    {
        if (source.Correcting) ValidateCorrectionComposition(source.Goods, source.OriginalGoods);
        var rows = new List<FinancialTransaction>();
        foreach (var line in source.Goods)
        {
            if (!line.UnitId.HasValue) throw new FormatException("У товара не указана единица измерения.");
            var target = current.Clone();
            target.Id = 0;
            target.TypeId = (int)ТипыТранзакций.Реализация;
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
            target.StoreBeforeId = line.StoreBeforeId;
            target.StoreAfterId = line.StoreAfterId;
            target.ResourceId = line.ResourceId;
            target.Quantity = await ConvertQuantityAsync(resources, line, token);
            target.Amount = source.Correcting ? CorrectionDifference(line, source.OriginalGoods) : line.Total;
            target.AmountRub = await ServiceRubAsync(resources, source, target, token);
            rows.Add(target);
        }
        return rows;
    }

    /// <summary>Возвращает товары, затем все услуги, включая последнюю ровно один раз.</summary>
    public static async Task<IReadOnlyList<FinancialTransaction>> BuildInvoiceAsync(DbManager resources,
        FinancialTransaction current, ServiceDocumentSource source, CancellationToken token = default)
    {
        var goods = await BuildGoodsAsync(resources, current, source, token);
        var services = await BuildServicesAsync(resources, current, source, token);
        return goods.Concat(services).ToArray();
    }

    private static async Task<decimal> ConvertQuantityAsync(DbManager resources, ServiceLineSource line,
        CancellationToken token)
    {
        if (!line.UnitId.HasValue) throw new FormatException("У позиции не указана единица измерения.");
        var units = await ResourceServiceData.ReadUnitsAsync(resources, line.ResourceId, token) ??
            throw new FormatException("Ресурс позиции недоступен.");
        if (units.Main is null) throw new FormatException("У ресурса нет основной единицы.");
        return (decimal)units.ConvertQuantity((double)(line.Quantity ?? 0), line.UnitId.Value, units.Main.Id);
    }

    private static async Task<decimal?> ServiceRubAsync(DbManager resources, ServiceDocumentSource source,
        FinancialTransaction target, CancellationToken token)
    {
        if (target.CurrencyId != 0)
            return await TransactionConversion.ToRubAsync(resources, 2, target.CurrencyId,
                target.ResourceId, target.Amount, target.Date, token);
        var rub = target.Amount * (source.Rate ?? 1);
        if (source.ContractAvailable && source.ContractCurrencyId.HasValue &&
            source.ContractCurrencyId != (int)Валюты.Рубль)
            return await TransactionConversion.ToRubAsync(resources, 2, source.ContractCurrencyId,
                null, rub, target.Date, token, allowEmptyCentralBankCode: false);
        return rub;
    }
}
