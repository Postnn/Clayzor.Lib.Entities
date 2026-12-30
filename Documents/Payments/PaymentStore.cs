using System.Data.Common;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Documents.SZ;
using Dapper;

namespace Clayzor.Lib.Entities.Documents.Payments;

/// <summary>Архив и две таблицы распределения используют транзакцию редактора ЭФ.</summary>
public static class PaymentStore
{
    /// <summary>Набор секций определён картой, а не произвольным именем таблицы.</summary>
    public static IDocumentStore<T> Create<T>(DocumentSources sources,DocumentDefinition<T> definition,PaymentOrigin? origin=null,bool verifiedArchive=false) where T:Payment
    {
        var proof=verifiedArchive?new SqlArchiveProof(type=>type is 2066 or 2259 or 2339):null;
        return new SqlDocumentStore<T>(sources,definition,[..definition.Sections.Select(k=>new AllocationRows(k,true))],proof,proof)
        {
            PrepareRelated=(origin??new PaymentOrigin()).Prepare<T>
        };
    }

    internal static async Task VerifyAsync<T>(DbConnection db,DbTransaction tx,DocumentSnapshot<T> source,
        DocumentContent<T> input,CancellationToken ct) where T:Payment
    {
        async Task<Choice> Require(SzFilter filter,int? id)
        {
            if(id is not >0)throw new DocumentRuleException("Не выбран обязательный реквизит.");
            var sql=filter.Query;
            if(filter.Source is not ("budget" or "basis"))sql=sql.Replace("dbo.","Справочники.dbo.");
            return (await db.QueryWithSqlContextAsync<Choice>(new(sql,filter.Args(id),tx,cancellationToken:ct)))
                .SingleOrDefault()??throw new DocumentRuleException("Реквизиты недоступны на дату платежа. Повторите выбор.");
        }
        await PaymentBases.Verify(db,tx,input,ct);
        var body=input.Body;
        var day=PaymentRules.Day(body,input.Header.Date);
        await Require(new("currency",day),body.Currency);
        foreach(var person in new[]{body.Payer,body.Recipient,body.PayerFor,body.RecipientFor}.Where(x=>x!=null).Distinct())
            await Require(new("payment-party",day),person);
        if(body is PaymentOrder {WithoutAccount:true} && await db.ExecuteScalarWithSqlContextAsync<int>(
            new(SQLQueries.PaymentPersonKind,new {id=body.Payer},tx,cancellationToken:ct))!=2)
            throw new DocumentRuleException("Оплата без открытия счёта доступна только физическому лицу.");
        foreach(var (id,person) in new[]{(body.PayerAccount,body.Payer),(body.RecipientAccount,body.Recipient)})
        {
            if(id==null)continue;
            var account=await Require(new("payment-account",day,person,body.Currency,Kind:source.Type.Code),id);
            if(id==body.PayerAccount && body is DatedPayment {PayerBank:>0} bank && account.Bank!=bank.PayerBank)
                throw new DocumentRuleException("Банк не соответствует счёту плательщика.");
        }
        var contract=input.Links.DeclaredBases.SingleOrDefault(x=>x.FieldId is 451 or 463 or 783);
        if(contract!=null)
        {
            var info=await Require(new("basis",day,contract.FieldId,Other:source.Type.Code),contract.BasisId);
            if(info.MissingBody || info.Starts?.Date>day.ToDateTime(default) || info.Ends?.Date<day.ToDateTime(default))
                throw new DocumentRuleException("Проверьте срок и доступность договора.");
            if(info.ByApplication && !input.Links.DeclaredBases.Any(x=>x.FieldId is 452 or 490 or 786))
                throw new DocumentRuleException("Выберите приложение договора.");
            if(info.SpecialBudget>0 && (body is MemorialOrder || input.Sections.Get<Allocation>("budget").Rows.IsEmpty))
                throw new DocumentRuleException(body is MemorialOrder?"Для ордера не подтверждено распределение по бюджету договора.":"Распределите сумму по бюджету.");
        }
        var vatDay=await PaymentRules.VatDay(input,async link=>DateOnly.FromDateTime(
            (await Require(new("basis",day,link.FieldId,Other:source.Type.Code),link.BasisId)).Stamp
                ??throw new DocumentRuleException("Дата основания недоступна.")));
        foreach(var section in input.Sections.Items)
        foreach(var line in input.Sections.Get<Allocation>(section.Key).Rows.Select(x=>x.Data))
        {
            if(section.Key=="budget")await Require(new("budget",day,contract?.BasisId),line.Item);
            else
            {
                var rate=await Require(new("vat",vatDay,body.Payer,Other:body.Recipient),line.Item);
                if((SzRules.Included(line.Amount,rate.Fraction)??0)!=line.Tax)
                    throw new DocumentRuleException("Изменилась ставка или сумма НДС.");
            }
        }
        foreach(var link in input.Links.Added.Where(x=>x.FieldId is 50 or 492))
        {
            var count=await db.ExecuteScalarWithSqlContextAsync<int>(new(SQLQueries.PaymentMemoAllowed,
                new {basis=link.BasisId,kind=link.BasisType,field=link.FieldId,type=source.Type.Code,id=source.Id,
                    date=input.Header.Date.ToDateTime(default)},tx,cancellationToken:ct));
            if(count!=1)throw new DocumentRuleException("Изменились условия привязки служебной записки.");
        }
    }
}
