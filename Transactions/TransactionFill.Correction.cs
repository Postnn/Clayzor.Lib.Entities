using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Entities.Transactions;

/// <summary>Полный план пересоздания цепочки без выполнения DML.</summary>
public sealed record CorrectionSetPlan
{
    /// <summary>Новые строки по всей цепочке.</summary>
    public IReadOnlyList<FinancialTransaction> Rows { get; init; } = [];
    /// <summary>Существующие строки, которые должны быть заменены.</summary>
    public IReadOnlyList<FinancialTransaction> Originals { get; init; } = [];
    /// <summary>Версии исходных документов для блокировки при записи.</summary>
    public IReadOnlyDictionary<int, DateTime> SourceStamps { get; init; } = new Dictionary<int, DateTime>();
    /// <summary>Коды документов от первого к последнему.</summary>
    public IReadOnlyList<int> ChainIds { get; init; } = [];
    /// <summary>Основная строка редактора — последняя услуга последнего документа.</summary>
    public int PrimaryIndex { get; init; }
}

public static partial class TransactionFill
{
    /// <summary>Вычисляет всю цепочку акта и читает существующие строки без изменений.</summary>
    public static async Task<CorrectionSetPlan> BuildCorrectionSetAsync(DbManager documents, DbManager people,
        DbManager resources, DbManager users, string? principal, int id, int expectedType,
        CancellationToken token = default)
    {
        var chain = await ReadCorrectionChainAsync(documents, id, expectedType, token);
        if (!chain.RequiresCorrection) return new() { ChainIds = chain.Ids };
        var rows = new List<FinancialTransaction>();
        var originals = new List<FinancialTransaction>();
        var stamps = new Dictionary<int, DateTime>();
        ServiceLineSource[] previous = [];
        ServiceLineSource[] previousGoods = [];
        for (var documentIndex = 0; documentIndex < chain.Ids.Count; documentIndex++)
        {
            var documentId = chain.Ids[documentIndex];
            var source = await ReadSource(documents, documentId, token);
            if (source.Header.ChangedAt is not DateTime stamp)
                throw new FormatException("У исходного документа нет версии.");
            stamps.Add(documentId, stamp);
            var service = await ServiceSource(documents, people, source, token);
            service = service with
            {
                Correcting = documentIndex > 0,
                OriginalLines = previous,
                OriginalGoods = previousGoods
            };
            var currentRows = await BuildInvoiceAsync(resources, new FinancialTransaction(), service, token);
            if (currentRows.Count == 0) throw new FormatException("Пустая позиция цепочки не разрешает удаление операций.");
            rows.AddRange(currentRows);
            previous = source.ServiceLines ?? [];
            previousGoods = source.Goods ?? [];
            var existing = await new TransactionDirectory().ByProofAsync(documents, users, principal, documentId, token);
            originals.AddRange(existing);
        }
        if (originals.Select(x => x.Id).Distinct().Count() != originals.Count)
            throw new FormatException("Повторный идентификатор в исходном наборе замены.");
        return new()
        {
            Rows = rows,
            Originals = originals,
            SourceStamps = stamps,
            ChainIds = chain.Ids,
            PrimaryIndex = rows.Count - 1
        };
    }

    private static async Task<ServiceDocumentSource> ServiceSource(DbManager documents, DbManager people,
        SourceSnapshot source, CancellationToken token)
    {
        var invoice = source.TypeId == (int)ТипыДокументов.ТТН;
        var contractField = invoice ? 707 : 584;
        var annexField = invoice ? 708 : 585;
        var contract = source.Links.Where(x => x.ChildId == source.Id && x.FieldId == contractField && x.BasisIsContract)
            .Select(x => (int?)x.BasisId).FirstOrDefault();
        var annex = source.Links.Where(x => x.ChildId == source.Id && x.FieldId == annexField &&
            x.BasisType == (int)ТипыДокументов.Приложение_к_договору).Select(x => (int?)x.BasisId).FirstOrDefault();
        SourceSnapshot? agreement = contract is int id ? await ReadAgreement(documents, id, token) : null;
        var performer = source.Int(invoice ? 589 : 582);
        var customer = source.Int(invoice ? 590 : 583);
        return new()
        {
            DocumentId = source.Id,
            DocumentDate = source.Header.Date,
            PostingDate = source.Date(invoice ? 758 : 804),
            CurrencyId = source.Int(invoice ? 722 : 806),
            Rate = source.Money(invoice ? 1044 : 1046),
            PerformerId = performer,
            CustomerId = customer,
            ProjectBefore = await Project(people, performer, token),
            ProjectAfter = await Project(people, customer, token),
            Description = source.Header.Description ?? "",
            Contract = contract,
            Annex = annex,
            ContractAvailable = agreement is not null,
            ContractUsesUe = agreement?.Flag("Flag1") == true,
            ContractCurrencyId = agreement?.IntColumn("КодРесурса2"),
            Lines = source.ServiceLines ?? [],
            Goods = source.Goods ?? []
        };
    }

    private partial record SourceSnapshot
    {
        internal object? RawColumn(string column) => Values[column];
        internal int? IntColumn(string column) => RawColumn(column) as int?;
        internal bool Flag(string column) => RawColumn(column) switch
        {
            true => true,
            byte value => value != 0,
            int value => value != 0,
            string value => value == "1",
            _ => false
        };
    }
}
