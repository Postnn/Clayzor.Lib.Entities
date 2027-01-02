using System.Data;
using System.Data.Common;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Documents;
using Dapper;

namespace Clayzor.Lib.Entities.Transactions;

/// <summary>Доказанные значения СЗ1 для заполнения без записи.</summary>
public sealed record Sz1Source
{
    /// <summary>Плательщик, поле 60.</summary>
    public int? Payer { get; init; }
    /// <summary>Получатель, поле 61.</summary>
    public int? Recipient { get; init; }
    /// <summary>Счёт получателя, поле 62.</summary>
    public int? RecipientStore { get; init; }
    /// <summary>Сумма, поле 68.</summary>
    public decimal? Amount { get; init; }
    /// <summary>Договор из связи поля 63.</summary>
    public int? Contract { get; init; }
    /// <summary>Приложение 2324 среди оснований поля 74.</summary>
    public int? Annex { get; init; }
}

/// <summary>Стороны договора или приложения и родительский договор.</summary>
public sealed record ContractSource
{
    /// <summary>Person1 из КодЛица1.</summary>
    public int? Person1 { get; init; }
    /// <summary>Person2 из КодЛица2.</summary>
    public int? Person2 { get; init; }
    /// <summary>Непосредственный родительский договор приложения.</summary>
    public int? ParentContract { get; init; }
}

/// <summary>Результат заполнения редактора конкретным документом.</summary>
public sealed record TransactionFillResult
{
    /// <summary>Есть активный перенесённый заполнитель.</summary>
    public bool Applied { get; init; }
    /// <summary>Есть обработчик, который обязан вычислить полный набор.</summary>
    public bool HasAutoFill { get; init; }
    /// <summary>Новый независимый снимок модели.</summary>
    public FinancialTransaction Model { get; init; } = new();
    /// <summary>Причина, по которой набор требует отдельного согласованного обработчика.</summary>
    public string? DeferredReason { get; init; }
    /// <summary>Полный набор для атомарной записи; основная строка первая.</summary>
    public IReadOnlyList<FinancialTransaction> Operations { get; init; } = [];
    /// <summary>Индекс строки, которая остаётся в редакторе.</summary>
    public int PrimaryOperationIndex { get; init; }
}

/// <summary>Чтение ЭФ и применение доказанных FillTransaction без финансового DML.</summary>
public static partial class TransactionFill
{
    /// <summary>СЗ1 заполняет только пустые целевые поля и всегда выбирает тип 1.</summary>
    public static FinancialTransaction ApplySz1(FinancialTransaction current, Sz1Source source)
    {
        var target = current.Clone();
        target.TypeId = (int)ТипыТранзакций.Оплата;
        target.GroupId = 1;
        target.PersonBeforeId ??= source.Payer;
        target.PersonAfterId ??= source.Recipient;
        target.StoreAfterId ??= source.RecipientStore;
        target.CurrencyId ??= (int)Валюты.Рубль;
        target.Amount ??= source.Amount;
        target.ContractDocumentId ??= source.Contract;
        target.AnnexDocumentId ??= source.Annex;
        return target;
    }

    /// <summary>Договор сохраняет заполненные обе стороны; иначе Person2 → ДО и Person1 → ПОСЛЕ.</summary>
    public static FinancialTransaction ApplyContract(FinancialTransaction current, ContractSource source)
    {
        if (current.PersonBeforeId.HasValue && current.PersonAfterId.HasValue) return current.Clone();
        var target = current.Clone();
        target.PersonBeforeId = source.Person2;
        target.PersonAfterId = source.Person1;
        return target;
    }

    /// <summary>Приложение дополнительно подставляет непосредственный договор.</summary>
    public static FinancialTransaction ApplyAnnex(FinancialTransaction current, ContractSource source)
    {
        var target = ApplyContract(current, source);
        target.ContractDocumentId = source.ParentContract;
        return target;
    }

    /// <summary>Читает только фактический тип доступного источника для выбора обработчика.</summary>
    public static async Task<int> SourceTypeAsync(DbManager documents, int documentId, CancellationToken token = default)
    {
        var rows = await documents.QueryRequiredAsync<int>(SQLQueries.SELECT_ТипИсточникаФинансовойОперации,
            new { Id = documentId }, token);
        return rows.SingleOrDefault() is > 0 ? rows.Single() : throw new FormatException("Документ-источник недоступен.");
    }

    /// <summary>Читает конкретный источник и вычисляет только известные заполнители.</summary>
    public static async Task<TransactionFillResult> FillAsync(DbManager documents, DbManager people, DbManager resources,
        FinancialTransaction current, int documentId, CancellationToken token = default)
    {
        if (documentId <= 0) throw new FormatException("Некорректный документ-источник.");
        var source = await ReadSource(documents, documentId, token);
        FinancialTransaction target;
        var applied = true;
        IReadOnlyList<FinancialTransaction> operations = [];
        if (source.TypeId == (int)ТипыДокументов.СЗ1)
            target = ApplySz1(current, source.Sz1(source));
        else if (source.TypeId == (int)ТипыДокументов.Приложение_к_договору)
            target = ApplyAnnex(current, source.Contract(source));
        else if (source.TypeId is (int)ТипыДокументов.Акт_услуг or (int)ТипыДокументов.ТТН)
        {
            var correctionField = source.TypeId == (int)ТипыДокументов.ТТН ? 1744 : 1750;
            if (source.Links.Any(x => x.FieldId == correctionField))
                throw new FormatException("Документ входит в цепочку корректировок. Используйте подтверждение полного пересоздания.");
            var service = await ServiceSource(documents, people, source, token);
            operations = await BuildInvoiceAsync(resources, current, service, token);
            applied = operations.Count > 0;
            target = applied ? operations[^1] : current.Clone();
        }
        else if (IsAdditional(source.TypeId))
        {
            var additional = await AdditionalSource(documents, people, source, token);
            operations = await BuildAdditionalAsync(resources, current, additional, token);
            applied = operations.Count > 0;
            target = applied ? operations[^1] : current.Clone();
        }
        else if (IsPayment(source.TypeId))
        {
            var payment = source.Payment(source);
            if (payment.BasisIds.Count > 1)
                return new()
                {
                    Applied = false,
                    Model = current.Clone(),
                    DeferredReason = "Платёж с несколькими СЗ требует атомарного обработчика полного набора; запись не выполнялась."
                };
            if (payment.CurrencyId is > 0)
                payment = payment with { CurrencyScale = await TransactionParties.CurrencyScaleAsync(people, payment.CurrencyId.Value, token) };
            payment = payment with
            {
                ProjectBefore = await Project(people, payment.DocumentTypeId == (int)ТипыДокументов.Мемориальный_ордер ?
                    payment.ActualPayer : payment.PayerBy, token),
                ProjectAfter = await Project(people, payment.DocumentTypeId == (int)ТипыДокументов.Мемориальный_ордер ?
                    payment.ActualRecipient : payment.RecipientBy, token)
            };
            var plan = await BuildPaymentPlanAsync(resources, current, payment, token);
            target = plan.Main;
            operations = plan.Operations;
        }
        else if (source.IsContract)
            target = ApplyContract(current, source.Contract(source));
        else
        {
            applied = false;
            target = current.Clone();
        }
        if (applied && (source.TypeId == (int)ТипыДокументов.СЗ1 || IsPayment(source.TypeId) ||
            source.TypeId is (int)ТипыДокументов.Акт_услуг or (int)ТипыДокументов.ТТН || IsAdditional(source.TypeId) ||
            !current.PersonBeforeId.HasValue || !current.PersonAfterId.HasValue))
        {
            target.ProjectBeforeId = await Project(people, target.PersonBeforeId, token);
            target.ProjectAfterId = await Project(people, target.PersonAfterId, token);
        }
        return new()
        {
            Applied = applied,
            HasAutoFill = source.TypeId == (int)ТипыДокументов.СЗ1 || source.TypeId == (int)ТипыДокументов.Приложение_к_договору ||
                source.TypeId is (int)ТипыДокументов.Акт_услуг or (int)ТипыДокументов.ТТН || IsAdditional(source.TypeId) ||
                IsPayment(source.TypeId) || source.IsContract,
            Model = target,
            Operations = applied ? operations.Count == 0 ? [target] : operations : [],
            PrimaryOperationIndex = (source.TypeId is (int)ТипыДокументов.Акт_услуг or (int)ТипыДокументов.ТТН ||
                IsAdditional(source.TypeId)) && operations.Count > 0 ? operations.Count - 1 : 0
        };
    }

    private static Task<int?> Project(DbManager people, int? person, CancellationToken token) =>
        person is > 0 ? TransactionParties.PersonProjectAsync(people, person.Value, token) : Task.FromResult<int?>(null);

    private static async Task<SourceSnapshot> ReadSource(DbManager documents, int id, CancellationToken token)
    {
        return await documents.RunDbAsync<SourceSnapshot>(SQLQueries.SELECT_ШапкаИсточникаФинансовойОперации, new { Id = id }, async db =>
        {
            await using var tx = await db.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
            var header = await db.QuerySingleOrDefaultAsync<SourceHeader>(Cmd(SQLQueries.SELECT_ШапкаИсточникаФинансовойОперации,
                new { Id = id }, tx, token)) ?? throw new FormatException("Документ-источник недоступен или не существует.");
            var fields = await db.QueryAsync<DocumentFieldInfo>(Cmd(SQLQueries.SELECT_ПоляИсточникаФинансовойОперации,
                new { TypeId = header.TypeId }, tx, token));
            var data = (await db.QueryAsync(Cmd(SQLQueries.SELECT_ДанныеИсточникаФинансовойОперации,
                new { Id = id }, tx, token))).Cast<IDictionary<string, object?>>().SingleOrDefault();
            var values = data is null ? DocumentValues.Empty : DocumentValues.Read(data.Where(x => DocumentValues.Layout.ContainsKey(x.Key)));
            var links = (await db.QueryAsync<SourceLink>(Cmd(SQLQueries.SELECT_СвязиИсточникаФинансовойОперации,
                new { Id = id }, tx, token))).ToArray();
            var services = header.TypeId is (int)ТипыДокументов.Акт_услуг or (int)ТипыДокументов.ТТН
                ? (await db.QueryAsync<ServiceLineSource>(Cmd(SQLQueries.SELECT_УслугиИсточникаФинансовойОперации,
                    new { Id = id }, tx, token))).ToArray() : [];
            var goods = header.TypeId is (int)ТипыДокументов.ТТН or (int)ТипыДокументов.Акт_перемещения or
                (int)ТипыДокументов.Акт_списания or (int)ТипыДокументов.Производство or (int)ТипыДокументов.Претензия
                ? (await db.QueryAsync<ServiceLineSource>(Cmd(header.TypeId == (int)ТипыДокументов.Претензия
                    ? SQLQueries.SELECT_ПозицииПретензииФинансовойОперации : SQLQueries.SELECT_ТоварыИсточникаФинансовойОперации,
                    new { Id = id }, tx, token))).ToArray() : [];
            await tx.CommitAsync(token);
            return new(header, fields.ToArray(), values, links, services, goods);
        });
    }

    private static CommandDefinition Cmd(string sql, object args, DbTransaction tx, CancellationToken token) =>
        new(sql, args, tx, commandType: CommandType.Text, cancellationToken: token);

    private sealed record SourceHeader(int Id, int TypeId, DateTime? Date, string? Description, bool IsContract,
        DateTime? ChangedAt = null);
    private sealed record SourceLink(int FieldId, int BasisId, int ChildId, int BasisType, int ChildType, bool BasisIsContract);

    private sealed partial record SourceSnapshot(SourceHeader Header, DocumentFieldInfo[] Fields, DocumentValues Values,
        SourceLink[] Links, ServiceLineSource[]? ServiceLines = null, ServiceLineSource[]? Goods = null)
    {
        internal int Id => Header.Id;
        internal int TypeId => Header.TypeId;
        internal bool IsContract => Header.IsContract;

        internal object? Value(int field)
        {
            var fieldInfo = Fields.SingleOrDefault(x => x.Id == field) ??
                throw new FormatException($"В типе документа не найдено поле {field}.");
            return fieldInfo.Column.Length == 0 ? null : Values[fieldInfo.Column];
        }

        internal int? Int(int field) => Value(field) is int id && id > 0 ? id : null;
        internal decimal? Money(int field) => Value(field) as decimal?;

        internal Sz1Source Sz1(SourceSnapshot source) => new()
        {
            Payer = Int(60), Recipient = Int(61), RecipientStore = Int(62), Amount = Money(68),
            Contract = Links.Where(x => x.ChildId == Id && x.FieldId == 63 && x.BasisIsContract)
                .Select(x => (int?)x.BasisId).FirstOrDefault(),
            Annex = Links.Where(x => x.ChildId == Id && x.FieldId == 74 && x.BasisType == (int)ТипыДокументов.Приложение_к_договору)
                .Select(x => (int?)x.BasisId).FirstOrDefault()
        };

        internal ContractSource Contract(SourceSnapshot source) => new()
        {
            Person1 = ValueByColumn("КодЛица1"), Person2 = ValueByColumn("КодЛица2"),
            ParentContract = TypeId == (int)ТипыДокументов.Приложение_к_договору
                ? Links.Where(x => x.ChildId == Id && x.BasisIsContract)
                    .Select(x => (int?)x.BasisId).FirstOrDefault()
                : null
        };

        private int? ValueByColumn(string column)
        {
            var match = Fields.FirstOrDefault(x => x.Column == column);
            return match is not null ? Values[column] as int? : null;
        }

    }
}
