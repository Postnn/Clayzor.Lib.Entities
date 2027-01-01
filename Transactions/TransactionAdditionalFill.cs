using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Documents;

namespace Clayzor.Lib.Entities.Transactions;

/// <summary>Проверенный источник дополнительных достижимых типов.</summary>
public sealed record AdditionalOperationSource
{
    /// <summary>Тип документа.</summary>
    public int DocumentTypeId { get; init; }
    /// <summary>Код документа.</summary>
    public int DocumentId { get; init; }
    /// <summary>Дата документа.</summary>
    public DateTime? DocumentDate { get; init; }
    /// <summary>Описание.</summary>
    public string Description { get; init; } = "";
    /// <summary>Валюта претензии.</summary>
    public int? CurrencyId { get; init; }
    /// <summary>Курс претензии.</summary>
    public decimal? Rate { get; init; }
    /// <summary>Лицо ДО.</summary>
    public int? PersonBefore { get; init; }
    /// <summary>Лицо ПОСЛЕ.</summary>
    public int? PersonAfter { get; init; }
    /// <summary>Проект ДО.</summary>
    public int? ProjectBefore { get; init; }
    /// <summary>Проект ПОСЛЕ.</summary>
    public int? ProjectAfter { get; init; }
    /// <summary>Основание.</summary>
    public int? Basis { get; init; }
    /// <summary>Договор.</summary>
    public int? Contract { get; init; }
    /// <summary>Приложение.</summary>
    public int? Annex { get; init; }
    /// <summary>Договор доступен.</summary>
    public bool ContractAvailable { get; init; }
    /// <summary>Договор использует УЕ.</summary>
    public bool ContractUsesUe { get; init; }
    /// <summary>Валюта договора.</summary>
    public int? ContractCurrencyId { get; init; }
    /// <summary>Позиции.</summary>
    public IReadOnlyList<ServiceLineSource> Positions { get; init; } = [];
}

public static partial class TransactionFill
{
    /// <summary>Переносит 2297/2338/2237/2176 без промежуточных Save.</summary>
    public static async Task<IReadOnlyList<FinancialTransaction>> BuildAdditionalAsync(DbManager resources,
        FinancialTransaction current, AdditionalOperationSource source, CancellationToken token = default)
    {
        if (!IsAdditional(source.DocumentTypeId)) throw new FormatException("Тип документа вне подтверждённого контура.");
        var rows = new List<FinancialTransaction>();
        foreach (var line in source.Positions)
        {
            var target = current.Clone();
            target.Id = 0;
            target.TypeId = source.DocumentTypeId switch
            {
                (int)ТипыДокументов.Акт_перемещения or (int)ТипыДокументов.Акт_списания => (int)ТипыТранзакций.Перемещение,
                (int)ТипыДокументов.Производство => (int)ТипыТранзакций.Производство,
                (int)ТипыДокументов.Претензия => (int)ТипыТранзакций.Штрафы,
                _ => throw new FormatException("Неизвестный дополнительный тип.")
            };
            target.GroupId = 2;
            target.Date = source.DocumentDate;
            target.ProofDocumentId = source.DocumentId;
            target.BasisDocumentId = source.Basis;
            target.ContractDocumentId = source.Contract;
            target.AnnexDocumentId = source.Annex;
            target.PersonBeforeId = source.PersonBefore;
            target.PersonAfterId = source.PersonAfter;
            target.ProjectBeforeId = source.ProjectBefore;
            target.ProjectAfterId = source.DocumentTypeId == (int)ТипыДокументов.Акт_списания ? null : source.ProjectAfter;
            target.Description = source.Description;
            target.StoreBeforeId = line.StoreBeforeId;
            target.StoreAfterId = source.DocumentTypeId == (int)ТипыДокументов.Акт_списания
                ? (int)Склады.Потери : line.StoreAfterId;
            target.ResourceId = line.ResourceId;
            if (source.DocumentTypeId == (int)ТипыДокументов.Претензия)
            {
                target.Quantity = line.Quantity;
                target.Amount = line.Total;
                target.CurrencyId = source.CurrencyId;
                if (source.ContractAvailable)
                {
                    if (source.ContractUsesUe) target.CurrencyId = 0;
                    if (!target.CurrencyId.HasValue) target.CurrencyId = source.ContractCurrencyId;
                }
                target.AmountRub = await ServiceRubAsync(resources, new ServiceDocumentSource
                {
                    CurrencyId = target.CurrencyId,
                    Rate = source.Rate,
                    ContractAvailable = source.ContractAvailable,
                    ContractUsesUe = source.ContractUsesUe,
                    ContractCurrencyId = source.ContractCurrencyId
                }, target, token);
            }
            else
            {
                target.Quantity = await ConvertQuantityAsync(resources, line, token);
                target.Amount = target.AmountRub = 0;
                target.CurrencyId = (int)Валюты.Рубль;
            }
            rows.Add(target);
        }
        return rows;
    }

    private static bool IsAdditional(int type) => type is (int)ТипыДокументов.Акт_перемещения or
        (int)ТипыДокументов.Акт_списания or (int)ТипыДокументов.Производство or (int)ТипыДокументов.Претензия;

    private static async Task<AdditionalOperationSource> AdditionalSource(DbManager documents, DbManager people,
        SourceSnapshot source, CancellationToken token)
    {
        int? personField = source.TypeId switch
        {
            (int)ТипыДокументов.Акт_перемещения => 765,
            (int)ТипыДокументов.Акт_списания => 1435,
            (int)ТипыДокументов.Производство => 832,
            _ => null
        };
        var before = source.TypeId == (int)ТипыДокументов.Претензия ? source.Int(1351) :
            personField is int first ? source.Int(first) : null;
        var after = source.TypeId == (int)ТипыДокументов.Претензия ? source.Int(1352) : before;
        int? contract = source.TypeId == (int)ТипыДокументов.Производство ? Link(source, 835, true, false) :
            source.TypeId == (int)ТипыДокументов.Претензия ? Link(source, 1353, true, false) : null;
        SourceSnapshot? agreement = source.TypeId == (int)ТипыДокументов.Претензия && contract is int id
            ? await ReadAgreement(documents, id, token) : null;
        return new()
        {
            DocumentTypeId = source.TypeId,
            DocumentId = source.Id,
            DocumentDate = source.Header.Date,
            Description = source.Header.Description ?? "",
            CurrencyId = source.TypeId == (int)ТипыДокументов.Претензия ? source.Int(1357) : null,
            Rate = source.TypeId == (int)ТипыДокументов.Претензия ? source.Money(1362) : null,
            PersonBefore = before,
            PersonAfter = after,
            ProjectBefore = await Project(people, before, token),
            ProjectAfter = source.TypeId == (int)ТипыДокументов.Акт_списания ? null : await Project(people, after, token),
            Basis = source.TypeId == (int)ТипыДокументов.Акт_перемещения ? Link(source, 1804, false, false) : null,
            Contract = contract,
            Annex = source.TypeId == (int)ТипыДокументов.Претензия ? Link(source, 1360, false, true) : null,
            ContractAvailable = agreement is not null,
            ContractUsesUe = agreement?.Flag("Flag1") == true,
            ContractCurrencyId = agreement?.IntColumn("КодРесурса2"),
            Positions = source.Goods ?? []
        };
    }

    private static async Task<SourceSnapshot?> ReadAgreement(DbManager documents, int id, CancellationToken token)
    {
        try { return await ReadSource(documents, id, token); }
        catch (Exception error) when (error is FormatException or DocumentRuleException) { return null; }
    }

    private static int? Link(SourceSnapshot source, int field, bool contract, bool annex) => source.Links
        .Where(x => x.ChildId == source.Id && x.FieldId == field && (!contract || x.BasisIsContract) &&
            (!annex || x.BasisType == (int)ТипыДокументов.Приложение_к_договору))
        .Select(x => (int?)x.BasisId).FirstOrDefault();
}
