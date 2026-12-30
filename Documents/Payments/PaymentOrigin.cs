using System.Data.Common;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Documents.Payments.Bank;
using Clayzor.Lib.Entities.Documents.SZ;
using Dapper;

namespace Clayzor.Lib.Entities.Documents.Payments;

/// <summary>Доказательства источника принадлежат конкретному открытию, вне сериализуемого тела платежа.</summary>
public sealed class PaymentOrigin
{
    private readonly Dictionary<int,(MemoSource Source,Contribution? Part,PaymentOrder? Filled)> memos=[];
    private (BankClient Client,ExchangeRow Row,int Currency,bool Fake,bool Fast)? exchange;

    /// <summary>Запоминает версию основания на момент заполнения или явного выбора.</summary>
    public void Remember(MemoSource source,Contribution? part,PaymentOrder? filled)=>memos[source.Id]=(source,part,filled);

    /// <summary>Одна строка обмена создаёт не более одной карточки.</summary>
    public void Remember(BankClient client,ExchangeRow row,int currency,bool fake,bool fast)
    {
        if(exchange!=null || row.Client!=client.Id || row.DocumentId!=null)throw new DocumentConflictException();
        exchange=(client,row,currency,fake,fast);
    }

    private ExchangeRow[]? reviewed;

    /// <summary>Сверяет актуальные отметки перед согласованием изменения с пользователем.</summary>
    public async Task<bool> ConfirmAsync<T>(IBankJournal journal,DocumentSnapshot<T> source,
        DocumentContent<T> input,IDocumentQuestions questions,CancellationToken ct) where T:Payment
    {
        reviewed=null;
        if(!source.HasForm || source.Content.Header==input.Header && source.Content.Body==input.Body)return true;
        var rows=await journal.Details(null,source.Id,null,ct);
        if(rows.Length==0){reviewed=[];return true;}
        var states=string.Join(" и ",new[]{rows.Any(x=>x.Exported!=null)?"выгружен":null,
            rows.Any(x=>x.Imported!=null)?"загружен":null}.Where(x=>x!=null));
        if(!await questions.ConfirmAsync("Платёж связан с банк-клиентом",
            $"Документ {states}. Изменение реквизитов может снять сопоставление. Продолжить?",ct))return false;
        reviewed=rows.OrderBy(x=>x.Id).ToArray();
        return true;
    }

    internal async Task<Func<int,Task>?> Prepare<T>(DbConnection db,DbTransaction tx,DocumentSnapshot<T> source,
        DocumentContent<T> input,CancellationToken ct) where T:Payment
    {
        foreach(var link in input.Links.Added.Where(x=>x.FieldId is 50 or 492))
        {
            if(!memos.TryGetValue(link.BasisId,out var fact) || fact.Source.Field!=link.FieldId || fact.Source.Kind!=link.BasisType)
                throw new DocumentRuleException("Повторите выбор служебной записки.");
            var memo=fact.Source;
            if(await db.ExecuteScalarWithSqlContextAsync<int>(new(SQLQueries.PaymentMemoVersion,
                new {memo.Id,memo.Mode,memo.Field,header=memo.Audit.HeaderUtc,body=memo.Audit.BodyUtc,type=source.Type.Code},
                tx,cancellationToken:ct))!=1)throw new DocumentConflictException();
            foreach(var type in new[]{2066,2259,2339})
            {
                var filter=new SzFilter("linked",memo.Header.Date,memo.Id,memo.Memo.Currency,memo.Kind,type).WithConversion(memo.Memo);
                var children=await db.QueryWithSqlContextAsync<Choice>(new(SQLQueries.SzLinked,filter.Args(null),tx,cancellationToken:ct));
                if(children.Any(x=>x.Id<=0 || x.MissingBody) || type==source.Type.Code && memo.Mode is 11 or 21 && children.Any())
                    throw new DocumentRuleException("Связанные платежи изменились или доступны не полностью. Обновите СЗ.");
            }
            foreach(var section in memo.Sections.Items)
            {
                var reread=await new AllocationRows(section.Key,false).ReadAsync(db,tx,memo.Id,source.Actor,ct);
                if(!section.Matches(reread))throw new DocumentConflictException();
            }
            if(!source.HasForm && memo.Memo is Correspondent chain && input.Body is PaymentOrder orderFromChain)
            {
                var paid=PaymentRules.Day(orderFromChain,input.Header.Date);
                async Task<Choice> Require(int? account,int? manager)
                {
                    var filter=new SzFilter("payment-account",paid,manager,183,Kind:2066);
                    if(account is not >0 || manager is not >0)throw new DocumentConflictException();
                    return (await db.QueryWithSqlContextAsync<Choice>(new(filter.Query.Replace("dbo.","Справочники.dbo."),
                        filter.Args(account),tx,cancellationToken:ct))).SingleOrDefault()??throw new DocumentConflictException();
                }
                var first=await Require(chain.Account,chain.Recipient);
                var second=await Require(chain.CorrespondentAccount,first.Bank);
                if(orderFromChain.RecipientAccount!=first.Id || orderFromChain.RecipientBic!=second.Bic ||
                   orderFromChain.RecipientClearing!=second.Number || second.Country!=188)
                    throw new DocumentRuleException("Проверьте оба звена расчётов через банк-корреспондент.");
            }
            if(memo.Memo is Contributions && (fact.Part==null || fact.Part.Amount!=input.Body.Amount ||
               input.Body is not PaymentOrder order || fact.Filled is not {} filled ||
               order.Kbk!=filled.Kbk || order.Period!=filled.Period || order.Purpose!=filled.Purpose || order.Okato!=filled.Okato))
                throw new DocumentRuleException("Сумма поручения не соответствует выбранной части СЗ.");
        }
        if(source.HasForm)
        {
            if(source.Content.Header!=input.Header || source.Content.Body!=input.Body)
            {
                var entries=await new SqlBankJournal.Access(db,tx,ct,source.Actor,false).Rows(null,document:source.Id);
                if(!(reviewed??[]).SequenceEqual(entries.OrderBy(x=>x.Id)))throw new DocumentConflictException();
                reviewed=null;
            }
            return null;
        }
        if(exchange==null && input.Body.ExchangeSource==null)return null;
        if(exchange is not {} context || context.Row.Id!=input.Body.ExchangeSource)
            throw new DocumentRuleException("Повторно откройте исходную запись БК. Новая ЭФ не создана.");
        var (client,row,currency,fake,fast)=context;
        var rights=await DocumentDb.Permissions(db,tx,"dbo.vwБанкКлиентДокументы",ct);
        if(!rights.CanBrowse || !rights.CanUpdate)throw new DocumentRuleException("Недостаточно прав для привязки БК.");
        var access=new SqlBankJournal.Access(db,tx,ct,source.Actor,rights.CanUpdate);
        if(await db.ExecuteScalarWithSqlContextAsync<int>(new(SQLQueries.BankLock,new {row.Id},tx,cancellationToken:ct))<0)
            throw new DocumentRuleException("Эта запись выписки занята. Обновите журнал.");
        var original=await access.Rows(client.Id,row.Id);
        if(original.Length!=1 || original[0]!=row || row.DocumentId!=null || !row.Targets(currency).Contains(source.Type.Code) ||
            (await access.Clients(client.Organization,client.Id)).SingleOrDefault()!=client)
            throw new DocumentRuleException("Строка БК изменилась или уже связана. Обновите журнал.");
        var accounts=await access.Read<Choice>(SQLQueries.BankAccount,new {org=client.Organization,client.Bank,number=row.Account});
        var body=input.Body;
        if(accounts.Length!=1 || accounts[0].Currency!=currency || body.Currency!=currency ||
           (row.Incoming?body.RecipientAccount:body.PayerAccount)!=accounts[0].Id ||
           (row.Incoming?body.Recipient:body.Payer)!=client.Organization || input.Header.Number!=row.Number ||
           input.Header.Date!=DateOnly.FromDateTime(row.Date) || body.Amount!=row.Amount ||
           (body is not PaymentOrder {WithoutAccount:true} && body.PayerNumber!=row.Debit) || body.RecipientNumber!=row.Credit)
            throw new DocumentRuleException("Дата, номер, сумма или счета расходятся с выпиской.");
        if((row.Incoming?body.RecipientFor:body.PayerFor)!=client.Organization ||
           row.PayerInn!="" && body.PayerInn!=row.PayerInn || row.RecipientInn!="" && body.RecipientInn!=row.RecipientInn)
            throw new DocumentRuleException("Стороны или ИНН не соответствуют выписке.");
        var person=row.Incoming?body.Payer:body.Recipient;
        var store=row.Incoming?body.PayerAccount:body.RecipientAccount;
        var expectedPerson=row.Incoming?row.Payer:row.Recipient;
        var expectedAccount=row.Incoming?row.DebitAccount:row.CreditAccount;
        if(!fake)
        {
            if(fast)
            {
                if(person!=client.Bank || currency!=183 || store==null)throw new DocumentConflictException();
            }
            else
            {
                if(expectedPerson>0 && expectedPerson!=person || expectedAccount>0 && expectedAccount!=store)
                    throw new DocumentRuleException("Изменились получатель или плательщик выписки.");
                var matches=await access.Read<Choice>(SQLQueries.BankPartyCandidatesInArchive,new
                {
                    owner=person,bank=(int?)null,number=row.Incoming?row.Debit:row.Credit,
                    inn=row.Incoming?row.PayerInn:row.RecipientInn,currency,day=PaymentRules.Day(body,input.Header.Date).ToDateTime(default)
                });
                if(store==null || !matches.Any(x=>x.Manager==person && x.Id==store))
                    throw new DocumentRuleException("Не подтверждён счёт контрагента из выписки.");
            }
        }
        else if(!row.Incoming || body is PaymentOrder {WithoutAccount:not true})throw new DocumentConflictException();
        return id=>access.Connect(row,id);
    }
}
