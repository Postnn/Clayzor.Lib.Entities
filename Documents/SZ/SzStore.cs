using System.Data.Common;
using Clayzor.Lib.DALC;
using Dapper;

namespace Clayzor.Lib.Entities.Documents.SZ;

/// <summary>Проверенный вариант выбора. Связанные значения повторно читаются при приёме.</summary>
public sealed class Choice
{
    /// <summary>Ключ справочника.</summary>
    public int Id {get;init;}
    /// <summary>Подпись для выбора.</summary>
    public string Title {get;init;}="";
    /// <summary>Название на латинице из действующей карточки.</summary>
    public string? Latin {get;init;}
    /// <summary>Адрес на латинице.</summary>
    public string? Address {get;init;}
    /// <summary>Наименование без составной подписи поиска.</summary>
    public string? Name {get;init;}
    /// <summary>Налоговый номер выбранного лица.</summary>
    public string? Inn {get;init;}
    /// <summary>Код постановки на учёт из действующей карточки.</summary>
    public string? Kpp {get;init;}
    /// <summary>Юридический адрес в русской карточке.</summary>
    public string? LocalAddress {get;init;}
    /// <summary>Корреспондентский счёт банка.</summary>
    public string? Clearing {get;init;}
    /// <summary>Банковский идентификационный код.</summary>
    public string? Bic {get;init;}
    /// <summary>Идентификатор иностранного банка.</summary>
    public string? Swift {get;init;}
    /// <summary>Отделение, указанное у расчётного счёта.</summary>
    public string? Branch {get;init;}
    /// <summary>Территория лица или банка.</summary>
    public int Country {get;init;}
    /// <summary>Подтверждённое лицо.</summary>
    public bool Verified {get;init;}
    /// <summary>Хранитель.</summary>
    public int Bank {get;init;}
    /// <summary>Распорядитель или исполнитель.</summary>
    public int Manager {get;init;}
    /// <summary>Вторая сторона.</summary>
    public int Other {get;init;}
    /// <summary>Ресурс.</summary>
    public int Currency {get;init;}
    /// <summary>Номер основания без служебного ключа.</summary>
    public string Number {get;init;}="";
    /// <summary>Особый режим номера контракта.</summary>
    public int? Special {get;init;}
    /// <summary>Единственный доступный договор основания или приложения.</summary>
    public int? AgreementId {get;init;}
    /// <summary>Взаиморасчёты требуют уточнения по приложению.</summary>
    public bool ByApplication {get;init;}
    /// <summary>Подписал ли реализацию куратор договора лично или через представителя.</summary>
    public bool? CuratorSigned {get;init;}
    /// <summary>У доступной архивной карточки отсутствуют требуемые данные формы.</summary>
    public bool MissingBody {get;init;}
    /// <summary>Корень допустимых статей выбранного договора.</summary>
    public int? SpecialBudget {get;init;}
    /// <summary>Тип основания.</summary>
    public int Kind {get;init;}
    /// <summary>Ставка в долях.</summary>
    public decimal? Fraction {get;init;}
    /// <summary>Сумма по основанию.</summary>
    public decimal? Amount {get;init;}
    /// <summary>Начало действия договора.</summary>
    public DateTime? Starts {get;init;}
    /// <summary>Последний день действия договора.</summary>
    public DateTime? Ends {get;init;}
    /// <summary>Дата основания.</summary>
    public DateTime? Stamp {get;init;}
    /// <inheritdoc/>
    public override string ToString()=>Title;
}

/// <summary>Фильтр одной версии зависимых полей.</summary>
public sealed record SzFilter(string Source,DateOnly Day,int? Manager=null,int? Currency=null,int? Other=null,
    int? Kind=null,bool Payer=false,bool Government=false)
{
    /// <summary>Доступные узлы текущего шага сверки оплат.</summary>
    public int[]? Members {get;init;}
    /// <summary>База для конвертации без промежуточного округления курса единицы.</summary>
    public decimal? Principal {get;init;}
    /// <summary>Режим пересчёта поручения из сохранённой редакции родителя.</summary>
    public int? Conversion {get;init;}
    /// <summary>Фиксированный курс применяется только при соответствующем режиме.</summary>
    public decimal? FixedRate {get;init;}
    /// <summary>Для сверки остатка берутся параметры той СЗ, для которой читается список.</summary>
    public SzFilter WithConversion(Memo parent)=>parent switch
    {
        Domestic d=>this with {Conversion=d.Mode,FixedRate=d.Mode==2?d.Rate:null},
        Correspondent c=>this with {Conversion=c.Mode,FixedRate=c.Mode==2?c.Rate:null},
        _=>this
    };
    /// <summary>Зафиксированная при открытии ветвь бюджета. Manager по-прежнему содержит код договора.</summary>
    public int? BudgetRoot {get;init;}
    /// <summary>Территория хранителя. 1 для РФ, −1 для других известных стран, 0 без ограничения.</summary>
    public int BankArea {get;init;}
    /// <summary>Проверять второе звено цепочки.</summary>
    public bool Intermediary {get;init;}
    internal string Query => Source switch
    {
        "person"=>SQLQueries.SzPeople, "bank"=>SQLQueries.SzBanks,"account"=>SQLQueries.SzAccounts,"account-bank"=>SQLQueries.SzAccountBank,"currency"=>SQLQueries.SzCurrencies,
        "account-owner"=>SQLQueries.SzAccountOwnerChanged,
        "cash-flow"=>SQLQueries.SzCashFlow,"advances"=>SQLQueries.SzAdvances,"fee"=>SQLQueries.SzFee,
        "passports"=>SQLQueries.SzPassports,"contract-lines"=>SQLQueries.SzContractLines,"invoice"=>SQLQueries.SzInvoice,"breakdown"=>SQLQueries.SzBreakdown,"working"=>SQLQueries.SzWorking,
        "prior"=>SQLQueries.SzPriorCommercial,"route"=>SQLQueries.SzRoute,"linked"=>SQLQueries.SzLinked,"candidates"=>SQLQueries.SzCandidates,
        "materials"=>SQLQueries.SzMaterials,"rate"=>SQLQueries.SzRate,
        "vat"=>SQLQueries.SzVat,"budget"=>SQLQueries.SzBudget,"basis"=>SQLQueries.SzBasis,
        _=>throw new DocumentRuleException("Неизвестный источник выбора.")
    };
    internal object Args(int? id,string search="") => new {Id=id,Date=Day.ToDateTime(TimeOnly.MinValue),Manager,
        Currency,Other,Kind,Payer,Government,BankArea,Intermediary,BudgetRoot,Principal,Conversion,FixedRate,Members,Search="%"+search.Trim()+"%"};
}

/// <summary>Разрешение значений в контексте открытой формы.</summary>
public interface ISzDirectory
{
    /// <summary>Повторный поиск ключа использует те же ограничения.</summary>
    Task<Choice[]> Find(SzFilter filter,string search,int? id,CancellationToken ct);
    /// <summary>Единственное правило для связки договора с заявленным типом основания.</summary>
    Task<PaymentSchedule?> ScheduleAsync(int contract,int kind,CancellationToken ct)=>Task.FromResult<PaymentSchedule?>(null);
    /// <summary>Разрешена работа с заявками в этом источнике.</summary>
    Task<bool> MayRequest(CancellationToken ct)=>Task.FromResult(false);
    /// <summary>Разрешено создание счёта у получателя.</summary>
    Task<bool> MayCreate(int recipient,CancellationToken ct);
    /// <summary>Предыдущая доступная карточка взносов.</summary>
    Task<int?> Previous(int payer,int id,DateOnly day,CancellationToken ct);
}

/// <summary>Данные текущего сотрудника без кеша между сеансами.</summary>
public sealed class SzDirectory(DocumentSources sources):ISzDirectory
{
    /// <inheritdoc/>
    public async Task<Choice[]> Find(SzFilter filter,string search,int? id,CancellationToken ct)
    {
        if(id<=0 && !(filter.Source=="prior" && id==0) || search.Length>200) throw new DocumentRuleException("Проверьте параметры поиска.");
        await sources.Actor.CurrentAsync(ct);
        var db=filter.Source switch { "working"=>sources.Users,"passports" or "cash-flow" or "advances" or "fee" or "contract-lines" or "invoice" or "breakdown" or "basis" or "budget" or "route" or "linked" or "candidates" or "materials" or "prior"=>sources.Archive,"person"=>sources.Persons,_=>sources.Resources };
        return [..await db.QueryRequiredAsync<Choice>(filter.Query,filter.Args(id,search),ct)];
    }

    /// <inheritdoc/>
    public async Task<PaymentSchedule?> ScheduleAsync(int contract,int kind,CancellationToken ct)
    {
        await sources.Actor.VerifyAsync(ct);
        var rows=await sources.Archive.QueryRequiredAsync<PaymentSchedule>(SQLQueries.SzSchedule,new {contract,kind},ct);
        return rows.SingleOrDefault();
    }

    /// <inheritdoc/>
    public async Task<bool> MayRequest(CancellationToken ct)=>
        (await sources.Actor.VerifyAsync(ct)).HasRole(Роли.Исполнитель_заявок_службы_поддержки_пользователей);

    /// <inheritdoc/>
    public async Task<bool> MayCreate(int recipient,CancellationToken ct)
    {
        await sources.Actor.VerifyAsync(ct);
        return (await sources.Persons.QueryRequiredAsync<int>(SQLQueries.SzNewAccount,new {recipient},ct)).Single()>0;
    }

    /// <inheritdoc/>
    public async Task<int?> Previous(int payer,int id,DateOnly day,CancellationToken ct)
    {
        await sources.Actor.VerifyAsync(ct);
        return (await sources.Archive.QueryRequiredAsync<int?>(SQLQueries.SzPrevious,
            new {payer,id,Date=day.ToDateTime(TimeOnly.MinValue)},ct)).SingleOrDefault();
    }
}

/// <summary>Фабрика рабочих адаптеров. Все операции входят в транзакцию ЭФ.</summary>
public static class SzStore
{
    /// <summary>Порядок наборов берётся из определения.</summary>
    public static IDocumentStore<T> Create<T>(DocumentSources sources,DocumentDefinition<T> definition) where T:Memo =>
        Create(sources,definition,false);

    /// <summary>Проверенный профиль архива повторно доказывает отсутствие зависимостей в транзакции.</summary>
    public static IDocumentStore<T> Create<T>(DocumentSources sources,DocumentDefinition<T> definition,bool verifiedArchive) where T:Memo
    {
        var proof=verifiedArchive?new SzArchive():null;
        return new SqlDocumentStore<T>(sources,definition,[..definition.Sections.Select(k=>new Rows(k))],proof,proof);
    }

    internal static async Task VerifyAsync<T>(DbConnection db,DbTransaction tx,DocumentSnapshot<T> original,
        DocumentContent<T> input,CancellationToken ct,ISzDirectory? access=null,SinglePayment? single=null) where T:Memo
    {
        async Task<Choice> Require(SzFilter filter,int? id)
        {
            if (id is not >0) throw new DocumentRuleException("Не выбран обязательный реквизит.");
            var sql=filter.Query;
            if(filter.Source is not ("budget" or "basis" or "passports")) sql=sql.Replace("dbo.","Справочники.dbo.");
            return (await db.QueryWithSqlContextAsync<Choice>(new(sql,filter.Args(id),tx,cancellationToken:ct)))
                .SingleOrDefault()??throw new DocumentRuleException("Реквизиты недоступны или изменились. Повторите выбор.");
        }
        var body=input.Body;
        var day=body.Due??input.Header.Date;
        var payer=await Require(new("person",day,Payer:true),body.Payer);
        // Фильтр ручного поиска не меняет заданного сервером получателя ЕНП.
        // Видимость лица, проверенность и принадлежность счёта обязательны в обоих случаях.
        var preset=body is TaxPayment {TaxKind:100} payment && single?.Matches(payment)==true;
        var retained=original.HasForm && original.Content.Body is TaxPayment prior &&
            body is TaxPayment current && SzRules.StoredSingle(prior,single) && prior.Recipient==current.Recipient &&
            prior.Account==current.Account && prior.TaxKind==current.TaxKind && current.Okato=="" && current.Oktmo=="";
        var recipient=await Require(new("person",day,Government:body is Fiscal && !preset && !retained),body.Recipient);
        if(!payer.Verified || !recipient.Verified)
            throw new DocumentRuleException("Плательщик или получатель не прошёл проверку. Повторите выбор.");
        await Require(new("currency",day),body.Currency);
        var currency=body is CurrencyTransfer transfer?transfer.PaymentCurrency:183;
        var account=await Require(new SzFilter("account",day,body.Recipient,currency,Kind:currency==183?1:2)
            {BankArea=body is Correspondent?-1:body is CurrencyTransfer?0:1},body.Account);
        if(account.Id!=body.Account || account.Manager!=body.Recipient || account.Currency!=currency || account.Bank<=0)
            throw new DocumentRuleException("Проверьте распорядителя, валюту и хранителя счёта получателя.");
        if(body is Fiscal && account.Country!=188)throw new DocumentRuleException("Для налогового платежа нужен рублёвый счёт в банке РФ.");
        if(preset && !retained && single?.RecipientBankId is int expectedBank && expectedBank!=account.Bank)
            throw new DocumentRuleException("Банк счёта ЕНП изменился. Проверьте реквизиты платежа.");
        if (body is Commercial c)
        {
            if(c is Correspondent && string.IsNullOrWhiteSpace(recipient.Inn))
                throw new DocumentRuleException("У получателя не указан ИНН.");
            if(c is CurrencyTransfer && string.IsNullOrWhiteSpace(account.Swift))
                throw new DocumentRuleException("У банка получателя не указан SWIFT.");
            if(c.Request!=(original.Content.Body as Commercial)?.Request)
            {
                if(c.Request<=0)throw new DocumentRuleException("Укажите целый положительный номер заявки.");
                if(c is Domestic && (access==null || !await access.MayRequest(ct)))
                    throw new DocumentRuleException("Право изменения заявки не подтверждено.");
            }
            if(c.PayerFor!=null) await Require(new("person",day),c.PayerFor);
            if(c.RecipientFor!=null) await Require(new("person",day),c.RecipientFor);
            if(SzRules.Route(account.Currency,account.Country)!=original.Type.Code)
                throw new DocumentRuleException("Счёт не соответствует типу записки.");
            var second=c switch {Correspondent x=>x.CorrespondentAccount,CurrencyTransfer x=>x.CorrespondentAccount,_=>null};
            if(second!=null)
            {
                var bank=await Require(new SzFilter("account",day,account.Bank,currency)
                    {Intermediary=true,BankArea=c is Correspondent?1:0},second);
                if(bank.Id!=second || bank.Manager!=account.Bank || bank.Currency!=currency || bank.Bank<=0)
                    throw new DocumentRuleException("Счёт корреспондента не соответствует банку получателя или валюте платежа.");
                if(c is Correspondent && (bank.Country!=188 || string.IsNullOrWhiteSpace(bank.Bic) || string.IsNullOrWhiteSpace(bank.Inn)))
                    throw new DocumentRuleException("Проверьте территорию, ИНН и БИК российского корреспондента.");
            }
        }
        if(body is Domestic or Correspondent && body.Currency!=183)
        {
            var mode=body is Domestic domestic?domestic.Mode:((Correspondent)(Memo)body).Mode;
            if(mode!=2)
            {
                var rate=await Require(new SzFilter("rate",mode==1?day.AddDays(-1):day,Currency:body.Currency)
                    {Principal=body.Amount},body.Currency);
                if(rate.Fraction is not >0 || rate.Amount is not >0)throw new DocumentRuleException("Курс не получен.");
            }
        }
        if(body is Contributions fund && original.Content.Body is Contributions old && old.Distributed!=fund.Distributed)
            throw new DocumentRuleException("Распределяемая сумма доступна только для чтения.");
        var agreement=input.Links.Items.FirstOrDefault(x=>x.FieldId is 63 or 549 or 175);
        var contract=agreement?.BasisId;
        if(agreement!=null && body is Commercial party)
        {
            var data=await Require(new("basis",day,agreement.FieldId,Other:original.Type.Code),contract);
            SzRules.RequireAgreement(party,day,data);
        }
        if(body is Commercial company)
        {
            var field=body is Domestic?74:body is Correspondent?550:176;
            var filter=new SzFilter("basis",day,field,Other:original.Type.Code);
            var active=input.Links.Items.Where(x=>x.FieldId==field).ToDictionary(x=>x.BasisId);
            var passport=input.Links.Items.SingleOrDefault(x=>x.FieldId is 676 or 186 or 551 && x.BasisType==2166);
            if(passport!=null)
            {
                if(contract==null)throw new DocumentRuleException("Проверьте договор паспорта сделки.");
                await Require(new("passports",day,contract),passport.BasisId);
            }
            foreach(var link in active.Values.Where(x=>x.Id==0 || x.BasisType==2324 || BasisImport.Monetary(x.BasisType) && x.BasisType!=2070))
            {
                var selected=await Require(filter,link.BasisId);
                if(selected.Kind!=link.BasisType || selected.Kind==2070 || selected.MissingBody)
                    throw new DocumentRuleException("Сначала проверьте состав основания.");
                if(selected.Kind==2324)SzRules.RequireAttachment(company,day,contract,selected);
                if(BasisImport.Monetary(selected.Kind) && (selected.Currency!=company.Currency ||
                   selected.Manager!=(company.RecipientFor??company.Recipient) || selected.Other!=(company.PayerFor??company.Payer)))
                    throw new DocumentRuleException("Изменились условия расчёта по основанию.");
                if(link.Id!=0 || !BasisImport.Monetary(selected.Kind))continue;
                if(company.Effects==null || !company.Effects.TryGetValue(link.BasisId,out var effect) ||
                   effect.Id!=link.BasisId || selected.Amount!=null && selected.Amount!=effect.Gross)
                    throw new DocumentConflictException();
                var zero=selected.Kind==2176?effect.SourceLines.Single().Item:(int?)null;
                if(zero!=null)
                {
                    var rate=await Require(new("vat",day,company.Payer,Other:company.Recipient),zero);
                    if(rate.Fraction!=0 || string.Concat(rate.Title.Where(c=>!char.IsWhiteSpace(c)))!="0%")
                        throw new DocumentConflictException();
                }
                var values=await db.QueryWithSqlContextAsync<Choice>(new(SQLQueries.SzBreakdown,
                    new {Manager=link.BasisId,selected.Kind,Other=zero},tx,cancellationToken:ct));
                if(!effect.SourceLines.SequenceEqual(values.Select(x=>new Allocation(x.Id,x.Amount??0,x.Fraction))) ||
                    effect.SourceLines.Sum(x=>x.Amount)!=effect.Gross)
                    throw new DocumentConflictException();
            }
            foreach(var invoice in input.Links.Items.Concat(input.Links.Removed).Where(x=>x.FieldId==null && x.BasisType==2070))
            {
                var doc=await Require(filter,invoice.BasisId);
                var rows=(await db.QueryWithSqlContextAsync<Choice>(new(SQLQueries.SzInvoice,
                    new {Manager=invoice.BasisId},tx,cancellationToken:ct))).ToArray();
                BasisImport.RequireSources(rows);
                if(invoice.Id==0 && (company.InvoiceSources==null ||
                    !company.InvoiceSources.TryGetValue(invoice.BasisId,out var members) ||
                    !members.SequenceEqual(rows.Select(x=>x.Id).Order())))throw new DocumentConflictException();
                var removing=input.Links.Removed.Contains(invoice);
                var owner=removing?original.Content.Links:input.Links;
                if(doc.Kind!=2070 || !removing && active.ContainsKey(doc.Id))throw new DocumentConflictException();
                foreach(var source in rows)
                {
                    if(!owner.Items.Any(x=>x.FieldId==field && x.BasisId==source.Id && x.BasisType==source.Kind))
                        throw new DocumentRuleException("Не подтверждена связь фактуры с составом реализации.");
                    var item=await Require(filter,source.Id);
                    if(item.Kind!=source.Kind || item.Currency!=doc.Currency || item.Manager!=doc.Manager || item.Other!=doc.Other)
                        throw new DocumentConflictException();
                }
            }
        }
        var vatDate=await DateForVat(input,async link=>await Require(
            new("basis",day,link.FieldId,Other:original.Type.Code),link.BasisId));
        foreach(var section in input.Sections.Items)
        foreach(var row in input.Sections.Get<Allocation>(section.Key).Rows)
        {
            if(section.Key=="budget") await Require(new("budget",day,contract),row.Data.Item);
            else
            {
                var rate=await Require(new("vat",vatDate,body.Payer,Other:body.Recipient),row.Data.Item);
                if(SzRules.Included(row.Data.Amount,rate.Fraction)!=row.Data.Tax)
                    throw new DocumentRuleException("Изменилась ставка или сумма НДС.");
            }
        }
    }

    /// <summary>Единая дата ставки для поля, диалога и проверки операции.</summary>
    public static async Task<DateOnly> DateForVat<T>(DocumentContent<T> input,Func<DocumentLink,Task<Choice>> load) where T:Memo
    {
        var bases=new List<Choice>();
        // В архиве встречаются связи других типов СЗ. Сохраняем их, не запрашивая по чужому полю.
        int? field=input.Body switch {Domestic=>74,Correspondent=>550,_=>null};
        if(field.HasValue)
            foreach(var link in input.Links.Items.Where(x=>x.FieldId==field && x.BasisType is 2283 or 2070 or 2078 or 2145 or 2176 or 2077))
                bases.Add(await load(link));
        return Settlement.VatDate(input.Header.Date,input.Body.Due??DateOnly.FromDateTime(DateTime.Today),bases);
    }

    private sealed class Rows(string key):ISqlDocumentSection
    {
        public string Key=>key;
        private string View=>key=="vat"?"dbo.vwПозицииСлужебокНаОплату":"dbo.vwПозицииСлужебокПоБюджету";
        private sealed record Stored(int Id,DateTime Stamp,int Item,decimal Amount,decimal? Tax);
        private Task<IEnumerable<Stored>> Load(DbConnection db,DbTransaction tx,int owner,CancellationToken ct) =>
            db.QueryWithSqlContextAsync<Stored>(new(SQLQueries.SzRows(key=="vat","read"),new {owner},tx,cancellationToken:ct));

        public async Task<IDocumentSection> ReadAsync(DbConnection db,DbTransaction tx,int id,int actor,CancellationToken ct)
        {
            var rights=await DocumentDb.Permissions(db,tx,View,ct);
            if(!rights.CanBrowse || actor<=0) throw new DocumentRuleException("Нет доступа к составу документа.");
            if(id==0) return SzRules.Section(key,0,[],rights);
            var data=await Load(db,tx,id,ct);
            return SzRules.Section(key,id,data.Select(x=>new DocumentRow<Allocation>(Guid.NewGuid(),id,key,x.Id,
                x.Stamp.Ticks,new(x.Item,x.Amount,x.Tax))),rights);
        }

        public async Task<IReadOnlyList<RowReceipt>> WriteAsync(DbConnection db,DbTransaction tx,int id,int actor,
            IDocumentSection changes,CancellationToken ct)
        {
            if(tx.Connection!=db || id<=0 || changes is not DocumentSection<Allocation> set ||
                set.Key!=key || set.DocumentId!=0 && set.DocumentId!=id || set.Validate().Any(x=>x.Blocks))
                throw new DocumentConflictException();
            var grants=await DocumentDb.Permissions(db,tx,View,ct);
            var position=await db.ExecuteScalarWithSqlContextAsync<int>(new(SQLQueries.SzRows(key=="vat","last"),
                new {Owner=id},tx,cancellationToken:ct));
            var written=new Dictionary<int,Guid>();
            var plan=set.Plan();
            var reordered=set.Reordered;
            foreach(var change in plan)
            {
                var before=change.Before;
                var after=change.After;
                if(actor<=0 || !(before==null ? grants.CanInsert : after==null ? grants.CanDelete : grants.CanUpdate))
                    throw new DocumentRuleException("Нет права на изменение состава.");
                var sql=SQLQueries.SzRows(key=="vat",before==null?"insert":after==null?"delete":"update");
                var args=new { Owner=id, Id=before?.Id, Stamp=before==null?(DateTime?)null:new DateTime(before.Version),
                    Position=reordered?change.Index+1:before==null?checked(++position):null, Item=after?.Data.Item,Amount=after?.Data.Amount,Tax=after?.Data.Tax };
                var result=await db.ExecuteScalarWithSqlContextAsync<int>(new(sql,args,tx,cancellationToken:ct));
                if(result<=0 || before!=null && result!=1) throw new DocumentConflictException();
                if(after!=null) written.Add(before?.Id??result,after.LocalId);
            }
            var saved=(await Load(db,tx,id,ct)).ToDictionary(x=>x.Id);
            return written.Select(x=>new RowReceipt(key,x.Value,x.Key,saved[x.Key].Stamp.Ticks)).ToArray();
        }
    }
}
