using System.Globalization;
using System.Text.RegularExpressions;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Documents.SZ;

namespace Clayzor.Lib.Entities.Documents.Payments.Bank;

/// <summary>Проект платежа из одной доступной строки. Никаких записей при открытии.</summary>
public sealed class BankDraft(IBankJournal journal,ISzDirectory directory,DocumentSources sources,string[]? fakeAccounts=null)
{
    private readonly Regex[] masks=(fakeAccounts??[]).Where(x=>!string.IsNullOrWhiteSpace(x))
        .Select(x=>new Regex(x,RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(50))).ToArray();

    /// <summary>Признаки входящего расчёта через банк получателя.</summary>
    public static bool Fast(string purpose)=>new[]{"МСС:","MCC:","Reservation","TID:","MID:"}
        .Any(x=>purpose.Contains(x,StringComparison.Ordinal));

    /// <summary>Предлагается только один доступный договор с известной карты данного вида.</summary>
    public async Task<int?> Previous(Payment body,int type,DateOnly date,CancellationToken ct)
    {
        if(type is not (2066 or 2339) || body.PayerFor==null || body.RecipientFor==null)return null;
        await sources.Actor.VerifyAsync(ct);
        var field=type==2066?451:783;
        var filter=new SzFilter("basis",date,field,Other:type);
        if(body.PayerFor==26906 || body.RecipientFor==26906)
        {
            var allowed=(await directory.Find(filter,"",null,ct)).Where(x=>x.Manager==body.RecipientFor && x.Other==body.PayerFor).ToArray();
            return allowed.Length==1?allowed[0].Id:null;
        }
        var values=(await sources.Archive.QueryRequiredAsync<int>(SQLQueries.PaymentPrevious,
            new {type,field,payer=body.PayerFor,recipient=body.RecipientFor,date=date.ToDateTime(default)},ct)).Distinct().ToArray();
        if(values.Length!=1)return null;
        var choice=(await directory.Find(filter,"",values[0],ct)).SingleOrDefault();
        return choice is {MissingBody:false} && choice.Starts?.Date<=date.ToDateTime(default) &&
            (choice.Ends==null || choice.Ends.Value.Date>=date.ToDateTime(default))?choice.Id:null;
    }
    /// <summary>Проверяет тип, направление и состав обеих сторон перед переносом в сессию.</summary>
    public async Task<DocumentContent<T>> Load<T>(DocumentSnapshot<T> source,DocumentContent<T> input,int record,
        PaymentOrigin origin,CancellationToken ct) where T:Payment
    {
        var row=(await journal.Details(record,null,null,ct)).SingleOrDefault();
        if(source.Id!=0 || row==null || row.DocumentId!=null || row.Imported==null || string.IsNullOrWhiteSpace(row.Payload))
            throw new DocumentRuleException("Строка выписки недоступна или уже связана.");
        var client=(await journal.Clients(ct)).SingleOrDefault(x=>x.Id==row.Client);
        var currency=await journal.Currency(row,ct);
        if(client==null || currency is not >0 || !row.Targets(currency).Contains(source.Type.Code))
            throw new DocumentRuleException("Проверьте валюту и допустимый вид документа.");
        var xml=BankCodec.ReadXml(row.Payload);
        var date=DateOnly.FromDateTime(row.Date);
        DateOnly? ReadDate(string name)
        {
            if(!xml.TryGetValue(name,out var text) || text=="")return null;
            return DateOnly.TryParseExact(text,"yyyyMMdd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var value)
                ?value:throw new DocumentRuleException("Проверьте дату в выписке.");
        }
        var debit=ReadDate("DateSpisano");
        var credit=ReadDate("DatePostupilo");
        var day=debit??credit??date;
        Payment body=input.Body with {ExchangeSource=record,Currency=currency,Amount=row.Amount,Rate=1,Purpose=xml.GetValueOrDefault("NaznacheniePlatezha","")};
        if(body is DatedPayment dated)body=dated with {Paid=day,Received=credit??debit??date};
        if(body is SwiftTransfer swift)body=swift with {Credit=row.Amount};
        var fake=row.Incoming && masks.Any(x=>x.IsMatch(row.Debit));
        var fast=row.Incoming && Fast(body.Purpose);
        foreach(var payer in new[]{true,false})
        {
            var own=payer!=row.Incoming;
            int? owner=own?client.Organization:payer?row.Payer:row.Recipient;
            var account=payer?row.DebitAccount:row.CreditAccount;
            var number=payer?row.Debit:row.Credit;
            var inn=payer?row.PayerInn:row.RecipientInn;
            if(payer && fake)
            {
                if(body is PaymentOrder order)body=order with {WithoutAccount=true,PayerNumber=number,PayerInn=inn};
                continue;
            }
            if(payer && fast)
            {
                if(currency!=183)throw new DocumentRuleException("Проверьте валюту входящего платежа через банк.");
                var bank=(await directory.Find(new("payment-party",day),"",client.Bank,ct)).SingleOrDefault();
                var accounts=await directory.Find(new("payment-account",day,client.Bank,183,Kind:source.Type.Code),"",null,ct);
                if(bank!=null && accounts.Length==1)
                {
                    body=PaymentParties.Account(PaymentParties.Person(body,true,bank),true,accounts[0]) with
                        {PayerNumber=number,PayerInn=inn};
                    continue;
                }
                owner=client.Bank;
                account=null;
            }
            var options=(await sources.Persons.QueryRequiredAsync<Choice>(SQLQueries.BankPartyCandidates,
                new {owner,bank=own?client.Bank:(int?)null,number,inn,currency,day=day.ToDateTime(default)},ct)).ToArray();
            if(account!=null)options=options.Where(x=>x.Id==account).ToArray();
            if(options.Length==1)
            {
                var store=options[0];
                var party=(await directory.Find(new("payment-party",day),"",store.Manager,ct)).SingleOrDefault();
                var choice=(await directory.Find(new("payment-account",day,store.Manager,currency,Kind:source.Type.Code),"",store.Id,ct)).SingleOrDefault();
                if(party!=null && choice!=null)
                {
                    body=PaymentParties.Account(PaymentParties.Person(body,payer,party),payer,choice);
                    body=payer?body with {PayerNumber=number,PayerInn=inn}:body with {RecipientNumber=number,RecipientInn=inn};
                    continue;
                }
            }
            if(own)throw new DocumentRuleException("Счёт организации неоднозначен или недоступен.");
            body=payer?body with {PayerName=row.PayerName,PayerInn=inn,PayerNumber=number}:
                body with {RecipientName=row.RecipientName,RecipientInn=inn,RecipientNumber=number};
        }
        origin.Remember(client,row,currency.Value,fake,fast);
        var data=input with {Body=(T)body,Header=input.Header with {Number=row.Number,Date=date,Choice=NumberChoice.Text}};
        if(body is not MemorialOrder)return data;
        var vat=(await directory.Find(new("vat",date,body.Payer,Other:body.Recipient),"",1,ct)).Single();
        return PaymentRules.Distribute(data,input.Sections.Get<Allocation>("vat").Add(new(1,row.Amount,SzRules.Included(row.Amount,vat.Fraction)??0)));
    }
}
