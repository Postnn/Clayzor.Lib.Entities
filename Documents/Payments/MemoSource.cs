using Clayzor.Lib.Entities.Documents.SZ;
using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Entities.Documents.Payments;

/// <summary>Прочитанное основание с маршрутом и полномочиями редактора СЗ.</summary>
public sealed record MemoSource(int Id,int Kind,int Field,int Mode,Memo Memo,DocumentHeader Header,
    DocumentSections Sections,DocumentLinks Links,DocumentAudit Audit)
{
    /// <summary>Применимость части определяется тем же профилем, что и у отправителя.</summary>
    public Contribution? SelectPart(int? part,Generations profile)
    {
        if(Memo is Contributions fund)
            return SzRules.Payable(fund,profile).SingleOrDefault(x=>x.Part==part)
                ??throw new DocumentRuleException("Часть взносов не найдена в указанном периоде.");
        if(part!=null)throw new DocumentRuleException("Часть применима только к записке по взносам.");
        return null;
    }
}

/// <summary>Доверенное чтение СЗ по видимой карточке, её типу и текущей связи.</summary>
public sealed class MemoReader(DocumentSources sources,ISzDirectory directory,Generations periods,SinglePayment? single=null)
{
    /// <summary>Недоступное основание не заменяется пустой формой.</summary>
    public async Task<MemoSource> Read(int id,int type,int? field,int target,CancellationToken ct)
    {
        var user=await sources.Actor.CurrentAsync(ct);
        var kind=(await sources.Archive.QueryRequiredAsync<int>(SQLQueries.PaymentSourceType,new {id},ct)).SingleOrDefault();
        var definitions=SzDefinitions.Register(single,periods,directory);
        async Task<MemoSource> Load<T>() where T:Memo
        {
            var store=SzStore.Create(sources,definitions.Get<T>(kind));
            var source=await store.ReadAsync(id,ct);
            source.Require(kind,id,user.Id);
            var data=source.Content;
            if(!source.HasForm || !source.Signs.Finished && data.Body is not Contributions ||
               target!=0 && (field==null || data.Body is Contributions))
                throw new DocumentRuleException("Состояние СЗ не допускает эту операцию.");
            SzFilter Filter(string name)=>new SzFilter(name,data.Header.Date,id,data.Body.Currency,kind,type).WithConversion(data.Body);
            var route=(await directory.Find(Filter("route"),"",null,ct)).SingleOrDefault();
            if(route==null || route.Kind!=type || field!=null && route.Id!=field ||
                route.Id!=(type==2066?50:492) || route.Manager is not (11 or 12 or 21 or 22))
                throw new DocumentRuleException("Нет допустимого маршрута для этого основания.");
            foreach(var code in new[]{2066,2259,2339})
            {
                var linked=await directory.Find(Filter("linked") with {Kind=code},"",null,ct);
                if(linked.Any(x=>x.Id<=0 || x.MissingBody) || code==type && route.Manager is 11 or 21 && linked.Length!=0)
                    throw new DocumentRuleException("Проверьте доступность и состав связанных платежей.");
            }
            if(target>0 && (route.Manager is not (12 or 22) ||
                (await directory.Find(Filter("candidates"),"",target,ct)).Length!=1))
                throw new DocumentRuleException("Платёж недоступен для привязки.");
            return new(id,kind,route.Id,route.Manager,data.Body,data.Header,data.Sections,data.Links,source.Audit);
        }
        return await (kind switch
        {
            2294 when type==2066=>Load<Domestic>(),2327 when type==2066=>Load<Correspondent>(),
            2295 when type==2259=>Load<CurrencyTransfer>(),2328 when type==2066=>Load<TaxPayment>(),
            2329 when type==2066=>Load<Contributions>(),
            _=>throw new DocumentRuleException("Тип основания не соответствует форме платежа.")
        });
    }
}
