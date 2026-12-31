using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Entities.Transactions;

/// <summary>Значения одного платежа после разрешения Field ID через метаданные ЭФ.</summary>
public sealed record PaymentSource
{
    /// <summary>Код документа.</summary>
    public int DocumentId { get; init; }
    /// <summary>Конкретный тип документа.</summary>
    public int DocumentTypeId { get; init; }
    /// <summary>Дата документа.</summary>
    public DateTime? DocumentDate { get; init; }
    /// <summary>Дата оплаты, если поле существует.</summary>
    public DateTime? PaymentDate { get; init; }
    /// <summary>Исходная валюта.</summary>
    public int? CurrencyId { get; init; }
    /// <summary>Исходная сумма.</summary>
    public decimal? Amount { get; init; }
    /// <summary>Курс оплаты.</summary>
    public decimal? Rate { get; init; }
    /// <summary>Точность валюты.</summary>
    public int CurrencyScale { get; init; } = 2;
    /// <summary>Лицо 1 документа для выбора типа операции.</summary>
    public int? Person1 { get; init; }
    /// <summary>Лицо 2 документа для выбора типа операции.</summary>
    public int? Person2 { get; init; }
    /// <summary>Плательщик By.</summary>
    public int? PayerBy { get; init; }
    /// <summary>Получатель By.</summary>
    public int? RecipientBy { get; init; }
    /// <summary>Фактический плательщик MOrder.</summary>
    public int? ActualPayer { get; init; }
    /// <summary>Фактический получатель MOrder.</summary>
    public int? ActualRecipient { get; init; }
    /// <summary>Проект фактического лица ДО.</summary>
    public int? ProjectBefore { get; init; }
    /// <summary>Проект фактического лица ПОСЛЕ.</summary>
    public int? ProjectAfter { get; init; }
    /// <summary>Счёт/склад ДО.</summary>
    public int? StoreBefore { get; init; }
    /// <summary>Счёт/склад ПОСЛЕ.</summary>
    public int? StoreAfter { get; init; }
    /// <summary>Договор.</summary>
    public int? Contract { get; init; }
    /// <summary>Приложение.</summary>
    public int? Annex { get; init; }
    /// <summary>Назначение платежа.</summary>
    public string Purpose { get; init; } = "";
    /// <summary>Описание шапки.</summary>
    public string DocumentDescription { get; init; } = "";
    /// <summary>Коды СЗ; базовый обработчик допускает не более одной.</summary>
    public IReadOnlyList<int> BasisIds { get; init; } = [];
    /// <summary>Поступившая сумма SWIFT, если поле существует.</summary>
    public decimal? ReceivedAmount { get; init; }
    /// <summary>Дата поступления.</summary>
    public DateTime? ReceivedDate { get; init; }
    /// <summary>Плательщик комиссии; 2 — получатель платежа.</summary>
    public int? TransactionPayer { get; init; }
}

/// <summary>Полный вычисленный набор одного платежа.</summary>
public sealed record PaymentPlan
{
    /// <summary>Основная операция.</summary>
    public FinancialTransaction Main { get; init; } = new();
    /// <summary>Дополнительные операции в порядке legacy.</summary>
    public IReadOnlyList<FinancialTransaction> Additional { get; init; } = [];
    /// <summary>Все строки для последующей единой транзакции.</summary>
    public IReadOnlyList<FinancialTransaction> Operations => new[] { Main }.Concat(Additional).ToArray();
}

public static partial class TransactionFill
{
    /// <summary>Читает подтверждённый контекст выбора типа платежа без применения заполнения.</summary>
    public static async Task<PaymentTypeContext> PaymentTypeContextAsync(DbManager documents, DbManager people,
        int documentId, CancellationToken token = default)
    {
        var snapshot = await ReadSource(documents, documentId, token);
        var payment = snapshot.Payment(snapshot);
        var before = payment.Person1;
        var after = payment.Person2;
        int? contractType = null;
        if (payment.Contract is int contract)
            contractType = (await documents.QueryRequiredAsync<int>(
                "SELECT КодТипаДокумента FROM dbo.vwДокументы WHERE КодДокумента=@Id",
                new { Id = contract }, token)).SingleOrDefault();
        if (payment.Contract.HasValue && contractType is null)
            throw new FormatException("Договор источника недоступен.");
        var ids = new[] { before, after }.Where(x => x.HasValue).Select(x => x!.Value).Distinct().ToArray();
        var banks = (await people.QueryRequiredAsync<PaymentBankRow>(
            "SELECT КодЛица AS Id,CONVERT(bit,CASE WHEN БИК<>'' OR SWIFT<>'' THEN 1 ELSE 0 END) AS Bank FROM dbo.vwЛица WHERE КодЛица IN @Ids",
            new { Ids = ids }, token)).ToArray();
        if (ids.Any(id => !banks.Any(x => x.Id == id)))
            throw new FormatException("Лицо источника недоступно.");
        return new()
        {
            DocumentTypeId = payment.DocumentTypeId,
            ContractTypeId = contractType,
            PersonBeforeId = before,
            PersonAfterId = after,
            BankBefore = before.HasValue && banks.Single(x => x.Id == before.Value).Bank,
            BankAfter = after.HasValue && banks.Single(x => x.Id == after.Value).Bank
        };
    }

    private sealed record PaymentBankRow
    {
        public int Id { get; init; }
        public bool Bank { get; init; }
    }

    /// <summary>Применяет базовый Payment.FillTransaction без дополнительных проводок.</summary>
    public static FinancialTransaction ApplyPayment(FinancialTransaction current, PaymentSource source)
    {
        if (source.BasisIds.Count > 1) throw new FormatException("Несколько СЗ требуют отдельного атомарного набора.");
        if (source.Rate is <= 0) throw new FormatException("Курс оплаты должен быть положительным.");
        if (source.CurrencyScale is < 0 or > 28) throw new FormatException("Некорректная точность валюты.");
        var target = current.Clone();
        target.TypeId ??= (int)ТипыТранзакций.Оплата;
        target.GroupId ??= 1;
        target.Date = source.PaymentDate ?? source.DocumentDate;
        target.ResourceId = source.CurrencyId;
        target.Quantity = source.Amount;
        if (source.Rate is null || source.Rate == 1)
        {
            target.Amount = source.Amount;
            target.CurrencyId = source.CurrencyId;
        }
        else
        {
            target.CurrencyId = 0;
            target.Amount = source.Amount is null ? null : decimal.Round(source.Amount.Value / source.Rate.Value,
                source.CurrencyScale);
        }
        var order = source.DocumentTypeId == (int)ТипыДокументов.Мемориальный_ордер;
        target.PersonBeforeId = order ? source.ActualPayer : source.PayerBy;
        target.PersonAfterId = order ? source.ActualRecipient : source.RecipientBy;
        target.ProjectBeforeId = source.ProjectBefore;
        target.ProjectAfterId = source.ProjectAfter;
        target.StoreBeforeId = source.StoreBefore;
        target.StoreAfterId = source.StoreAfter;
        target.Description = source.Purpose + "\n" + source.DocumentDescription;
        target.BasisDocumentId = source.BasisIds.Count == 1 ? source.BasisIds[0] : null;
        target.ContractDocumentId = source.Contract;
        target.AnnexDocumentId = source.Annex;
        target.ProofDocumentId = source.DocumentId;
        return target;
    }

    /// <summary>Вычисляет основную запись, комиссию либо «в пути» с исходным приоритетом.</summary>
    public static async Task<PaymentPlan> BuildPaymentPlanAsync(DbManager resources, FinancialTransaction current,
        PaymentSource source, CancellationToken token = default)
    {
        var main = ApplyPayment(current, source);
        main.AmountRub = await PaymentRub(resources, source, main, token);
        if (source.ReceivedAmount.HasValue && source.Amount != source.ReceivedAmount)
        {
            if (source.Amount is null) throw new FormatException("Не задана отправленная сумма.");
            var difference = source.Amount.Value - source.ReceivedAmount.Value;
            main.Quantity = source.ReceivedAmount;
            main.Amount = RateAmount(source.ReceivedAmount.Value, source);
            main.AmountRub = await PaymentRub(resources, source, main, token);
            var extra = new FinancialTransaction
            {
                TypeId = main.TypeId,
                GroupId = main.GroupId,
                Date = source.ReceivedDate,
                ResourceId = source.CurrencyId,
                CurrencyId = source.CurrencyId,
                Quantity = difference,
                Amount = RateAmount(difference, source),
                StoreBeforeId = main.StoreBeforeId,
                StoreAfterId = -3,
                ProjectAfterId = null,
                BasisDocumentId = main.BasisDocumentId,
                ProofDocumentId = main.ProofDocumentId,
                Description = $"Оплата за перевод банка по документу с кодом {source.DocumentId}"
            };
            if (source.TransactionPayer == 2)
            {
                extra.PersonBeforeId = main.PersonBeforeId;
                extra.PersonAfterId = main.PersonAfterId;
                extra.ProjectBeforeId = main.ProjectAfterId;
                extra.ContractDocumentId = main.ContractDocumentId;
                extra.AnnexDocumentId = main.AnnexDocumentId;
            }
            else
            {
                extra.PersonBeforeId = extra.PersonAfterId = main.PersonBeforeId;
                extra.ProjectBeforeId = main.ProjectBeforeId;
            }
            extra.AmountRub = source.CurrencyId == 0
                ? await TransactionConversion.ToRubAsync(resources, 2, source.CurrencyId, null, source.Amount,
                    source.DocumentDate, token, allowEmptyCentralBankCode: false)
                : await TransactionConversion.ToRubAsync(resources, 1, source.CurrencyId, source.CurrencyId,
                    extra.Amount, extra.Date, token);
            return new() { Main = main, Additional = [extra] };
        }
        if (source.ReceivedDate.HasValue && source.ReceivedDate != source.PaymentDate)
        {
            var extra = new FinancialTransaction
            {
                TypeId = main.TypeId,
                GroupId = main.GroupId,
                Date = source.ReceivedDate,
                Quantity = main.Quantity,
                ResourceId = main.ResourceId,
                CurrencyId = main.CurrencyId,
                Amount = source.ReceivedAmount.HasValue ? RateAmount(source.ReceivedAmount.Value, source) : main.Amount,
                StoreAfterId = main.StoreAfterId,
                PersonAfterId = main.PersonAfterId,
                ProjectAfterId = main.ProjectAfterId,
                Description = main.Description,
                BasisDocumentId = main.BasisDocumentId,
                ContractDocumentId = main.ContractDocumentId,
                AnnexDocumentId = main.AnnexDocumentId,
                ProofDocumentId = main.ProofDocumentId
            };
            extra.AmountRub = !source.ReceivedAmount.HasValue ? main.AmountRub : main.CurrencyId == 0
                ? await TransactionConversion.ToRubAsync(resources, 2, source.CurrencyId, null, source.ReceivedAmount,
                    source.ReceivedDate, token, allowEmptyCentralBankCode: false)
                : await TransactionConversion.ToRubAsync(resources, 1, source.CurrencyId, source.CurrencyId,
                    extra.Amount, extra.Date, token);
            main.StoreAfterId = -1;
            main.PersonAfterId = main.PersonBeforeId;
            extra.StoreBeforeId = -1;
            extra.PersonBeforeId = main.PersonBeforeId;
            main.ProjectAfterId = main.ProjectBeforeId;
            extra.ProjectBeforeId = main.ProjectAfterId;
            return new() { Main = main, Additional = [extra] };
        }
        return new() { Main = main };
    }

    private static decimal RateAmount(decimal amount, PaymentSource source) => source.Rate is null or 1
        ? amount : decimal.Round(amount / source.Rate.Value, source.CurrencyScale);

    private static bool IsPayment(int type) => type is (int)ТипыДокументов.Платёжное_поручение or
        (int)ТипыДокументов.SWIFT or (int)ТипыДокументов.Мемориальный_ордер;

    private static Task<decimal?> PaymentRub(DbManager resources, PaymentSource source, FinancialTransaction target,
        CancellationToken token)
    {
        if (target.CurrencyId != 0)
            return TransactionConversion.ToRubAsync(resources, 1, target.CurrencyId, target.ResourceId,
                target.Amount, target.Date, token);
        if (source.CurrencyId == (int)Валюты.Рубль) return Task.FromResult(source.Amount);
        return TransactionConversion.ToRubAsync(resources, 2, source.CurrencyId, null, source.Amount,
            target.Date, token, allowEmptyCentralBankCode: false);
    }

    private partial record SourceSnapshot
    {
        internal PaymentSource Payment(SourceSnapshot source)
        {
            var order = TypeId == (int)ТипыДокументов.Мемориальный_ордер;
            var fields = TypeId switch
            {
                (int)ТипыДокументов.Платёжное_поручение => new PaymentFields(1, 788, 2, 1444, 3, 4, 578, 23, 5, 1048, 22, 451, 452, 50, 7),
                (int)ТипыДокументов.SWIFT => new PaymentFields(458, 789, 459, 1443, 460, 461, 675, 462, 491, 1482, 493, 463, 490, 492, 908, 909, 1480),
                (int)ТипыДокументов.Мемориальный_ордер => new PaymentFields(774, 789, 775, 1445, 776, 782, null, 777, 787, 1804, 778, 783, 786, null),
                _ => throw new FormatException("Неизвестный платёжный документ.")
            };
            return new()
            {
                DocumentId = Id,
                DocumentTypeId = TypeId,
                DocumentDate = Header.Date,
                PaymentDate = fields.PaymentDate is int day ? Date(day) : null,
                CurrencyId = Int(fields.Currency),
                Amount = Money(fields.Amount),
                Rate = Money(fields.Rate),
                ReceivedAmount = fields.ReceivedAmount is int received ? Money(received) : null,
                ReceivedDate = fields.ReceivedDate is int receivedDay ? Date(receivedDay) : null,
                TransactionPayer = fields.TransactionPayer is int payer ? Int(payer) : null,
                Person1 = Int(fields.Payer),
                Person2 = Int(fields.Recipient),
                PayerBy = Int(fields.PayerBy),
                RecipientBy = Int(fields.RecipientBy),
                ActualPayer = order ? Int(fields.Payer) : null,
                ActualRecipient = order ? Int(fields.Recipient) : null,
                StoreBefore = Int(fields.StoreBefore),
                StoreAfter = Int(fields.StoreAfter),
                Contract = Link(fields.Contract, true),
                Annex = Link(fields.Annex, false),
                Purpose = Text(fields.Purpose) ?? "",
                DocumentDescription = Header.Description ?? "",
                BasisIds = fields.Bases is int field ? Links.Where(x => x.ChildId == Id && x.FieldId == field)
                    .Select(x => x.BasisId).Distinct().Order().ToArray() : []
            };
        }

        internal DateTime? Date(int field) => Value(field) as DateTime?;
        private string? Text(int field) => Value(field) as string;
        private int? Link(int? field, bool contract) => field is int id ? Links.Where(x => x.ChildId == Id &&
            x.FieldId == id && (!contract || x.BasisIsContract) &&
            (contract || x.BasisType == (int)ТипыДокументов.Приложение_к_договору))
            .Select(x => (int?)x.BasisId).FirstOrDefault() : null;

        private sealed record PaymentFields(int Payer, int PayerBy, int Recipient, int RecipientBy,
            int StoreBefore, int StoreAfter, int? PaymentDate, int Amount, int Currency, int Rate,
            int Purpose, int Contract, int Annex, int? Bases, int? ReceivedDate = null,
            int? ReceivedAmount = null, int? TransactionPayer = null);
    }
}
