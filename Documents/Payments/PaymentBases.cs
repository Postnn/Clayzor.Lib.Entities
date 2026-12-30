using System.Data.Common;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Documents.SZ;
using Dapper;

namespace Clayzor.Lib.Entities.Documents.Payments;

/// <summary>Отбор предков, прямых потомков и дат по ролям конкретного поля.</summary>
public sealed class PaymentBases(DocumentSources sources,ISzDirectory directory)
{
    internal sealed record Fact
    {
        /// <summary>Номер карточки.</summary>
        public int Id {get;init;}
        /// <summary>Тип основания.</summary>
        public int Kind {get;init;}
        /// <summary>Дата основания.</summary>
        public DateTime Stamp {get;init;}
        /// <summary>Номер на бланке.</summary>
        public string Number {get;init;}="";
        /// <summary>Название.</summary>
        public string Title {get;init;}="";
        /// <summary>Ключ подтверждённого тела.</summary>
        public int? Body {get;init;}
        /// <summary>Детализация расчётов.</summary>
        public int? Mode {get;init;}
        /// <summary>Расчёт в условных единицах.</summary>
        public bool Units {get;init;}
        /// <summary>Правило расчёта.</summary>
        public string Formula {get;init;}="";
        /// <summary>Первая сторона.</summary>
        public int? FirstParty {get;init;}
        /// <summary>Вторая сторона.</summary>
        public int? SecondParty {get;init;}
        /// <summary>Счёт первой стороны.</summary>
        public int? FirstAccount {get;init;}
        /// <summary>Счёт второй стороны.</summary>
        public int? SecondAccount {get;init;}
        /// <summary>Ресурс расчёта.</summary>
        public int? Currency {get;init;}
        /// <summary>Сумма.</summary>
        public decimal? Amount {get;init;}
        /// <summary>Куратор.</summary>
        public int? Curator {get;init;}
        /// <summary>Корень бюджета.</summary>
        public int? Budget {get;init;}
        /// <summary>Начало действия.</summary>
        public DateTime? Starts {get;init;}
        /// <summary>Конец действия.</summary>
        public DateTime? Ends {get;init;}
    }

    private sealed record Edge(int Parent,int Child,int Field);

    /// <summary>Доступный тип, без угадывания по номеру или URL.</summary>
    public async Task<int> SourceType(int id,CancellationToken ct)
    {
        await sources.Actor.VerifyAsync(ct);
        return (await sources.Archive.QueryRequiredAsync<int>(SQLQueries.PaymentSourceType,new {id},ct)).SingleOrDefault();
    }

    /// <summary>Роль проверяется по сторонам договора платежа, а не по текущему идентификатору окна.</summary>
    public async Task<bool> Finance<T>(DocumentSnapshot<T> source,CancellationToken ct) where T:Payment
    {
        if(!source.HasForm || !source.Signs.Finished)return false;
        var actor=await sources.Actor.VerifyAsync(ct);
        var body=source.Content.Body;
        if(actor.Id!=source.Actor || body.PayerFor is not >0 || body.RecipientFor is not >0)return false;
        return (await sources.Users.QueryRequiredAsync<int>(SQLQueries.PaymentFinanceRole,
            new {actor=actor.Id,first=body.PayerFor,second=body.RecipientFor},ct)).Single()>0;
    }

    /// <summary>Список видимых заголовков. Отсутствие хотя бы одного основания не считается пустым документом.</summary>
    public async Task<IReadOnlyDictionary<int,string>> Captions(DocumentLinks links,CancellationToken ct)
    {
        var ids=links.DeclaredBases.Select(x=>x.BasisId).Distinct().ToArray();
        if(ids.Length==0)return new Dictionary<int,string>();
        await sources.Actor.CurrentAsync(ct);
        var values=await sources.Archive.QueryRequiredAsync<Fact>(SQLQueries.PaymentBasisFacts,new {ids},ct);
        if(values.Count()!=ids.Length || values.Any(x=>links.DeclaredBases.Any(y=>y.BasisId==x.Id && y.BasisType!=x.Kind)))
            throw new DocumentRuleException("Не все основания доступны.");
        return values.ToDictionary(x=>x.Id,x=>$"№ {x.Number} от {x.Stamp:dd.MM.yyyy} {x.Title}".Trim());
    }

    /// <summary>Единственный счёт на предоплату по сторонам и сумме.</summary>
    public async Task<int?> Advance(Payment body,CancellationToken ct)
    {
        if(body is MemorialOrder || body.Amount is not >0 || body.PayerFor==null || body.RecipientFor==null)return null;
        await sources.Actor.VerifyAsync(ct);
        var values=(await sources.Archive.QueryRequiredAsync<int>(SQLQueries.PaymentAdvance,
            new {payer=body.PayerFor,recipient=body.RecipientFor,body.Currency,body.Amount},ct)).ToArray();
        return values.Length==1?values[0]:null;
    }

    /// <summary>Собирает согласованную замену только по объявленным типам и доступным метаданным.</summary>
    public async Task<DocumentContent<T>> Add<T>(DocumentDefinition<T> definition,DocumentContent<T> input,
        int id,int? field,CancellationToken ct) where T:Payment
    {
        var links=input.Links;
        var day=PaymentRules.Day(input.Body,input.Header.Date);
        var actor=(await sources.Actor.VerifyAsync(ct)).Id;
        var pending=new Queue<int>();
        var inspected=new HashSet<int>();
        pending.Enqueue(id);
        while(pending.TryDequeue(out var key))
        {
            if(!inspected.Add(key))continue;
            if(inspected.Count>100)throw new DocumentRuleException("Слишком много зависимых оснований. Сверьте связи.");
            var kind=await SourceType(key,ct);
            var rule=definition.Bases.SingleOrDefault(x=>x.AllowedTypes.Contains(kind));
            if(rule==null || rule.FieldId is 50 or 492 || key==id && field!=null && rule.FieldId!=field)
                throw new DocumentRuleException("Тип основания недоступен для этого поля.");
            var candidate=(await directory.Find(new("basis",day,rule.FieldId,Other:definition.Map.Type),"",key,ct)).SingleOrDefault();
            if(candidate==null || candidate.Kind!=kind || candidate.MissingBody)
                throw new DocumentRuleException("Состав или тип основания не подтверждён.");
            var old=links.DeclaredBases.Where(x=>x.FieldId==rule.FieldId).ToArray();
            if(!old.Any(x=>x.BasisId==key))
            {
                if(!rule.Multiple && old.Length!=0 && key!=id)
                    throw new DocumentRuleException("Связанный договор или приложение отличается от выбранного.");
                var keep=rule.Multiple?old.Select(x=>new BasisChoice(x.BasisId,x.BasisType)):[];
                links=links.Set(rule.FieldId,[..keep,new(key,kind)]);
            }
            var edges=await Edges([key],ct);
            foreach(var edge in edges)
            {
                if(edge.Child==key && edge.Field is 119 or 1196 or 417 or 1201 or 584 or 707 or 1353 or 585 or 708 or 1360 or 791 or 1145 or 677)
                    pending.Enqueue(edge.Parent);
                if(edge.Field is 1504 or 1579 or 1635)
                    pending.Enqueue(edge.Child==key?edge.Parent:edge.Child);
                if(edge.Parent==key && edge.Field is 791 or 1145)pending.Enqueue(edge.Child);
            }
            if(key==id && kind is (>=2300 and <=2313) or 2340 && candidate.ByApplication)
            {
                var apps=edges.Where(x=>x.Parent==id && x.Field==677).ToArray();
                if(apps.Length==1)pending.Enqueue(apps[0].Child);
            }
        }
        if((await sources.Actor.VerifyAsync(ct)).Id!=actor)throw new DocumentConflictException();
        var result=input with {Links=links};
        var agreement=links.DeclaredBases.SingleOrDefault(x=>x.FieldId is 451 or 463 or 783);
        if(agreement!=null)
        {
            var data=(await sources.Archive.QueryRequiredAsync<Fact>(SQLQueries.PaymentBasisFacts,new {ids=new[]{agreement.BasisId}},ct)).Single();
            var value=(Payment)input.Body;
            foreach(var payer in new[]{true,false})
            {
                if((payer?value.Payer:value.Recipient)!=null)continue;
                var party=payer?data.SecondParty:data.FirstParty;
                if(party is not >0)continue;
                var selection=(await directory.Find(new("payment-party",day),"",party,ct)).SingleOrDefault();
                if(selection==null)continue;
                value=PaymentParties.Person(value,payer,selection);
                var account=payer?data.SecondAccount:data.FirstAccount;
                if(account is >0 && (await directory.Find(new("payment-account",day,party,value.Currency,Kind:definition.Map.Type),
                    "",account,ct)).SingleOrDefault() is {} store)
                    value=PaymentParties.Account(value with {Currency=value.Currency??store.Currency},payer,store);
            }
            result=result with {Body=(T)value};
        }
        return await Recalculate(result,ct);
    }

    private async Task<Edge[]> Edges(int[] ids,CancellationToken ct)=>
        [..await sources.Archive.QueryRequiredAsync<Edge>(SQLQueries.PaymentEdges,new {ids},ct)];

    /// <summary>Снятие не уничтожает общий инвойс у второй реализации.</summary>
    public async Task<DocumentLinks> Remove(DocumentLinks links,DocumentLink item,CancellationToken ct)
    {
        if(!links.DeclaredBases.Contains(item))throw new DocumentConflictException();
        await sources.Actor.VerifyAsync(ct);
        var ids=links.DeclaredBases.Select(x=>x.BasisId).Distinct().ToArray();
        var edges=await Edges(ids,ct);
        var remove=new HashSet<int>{item.BasisId};
        var trades=links.DeclaredBases.Where(x=>x.FieldId is 1623 or 1628).Select(x=>x.BasisId).ToHashSet();
        foreach(var group in edges.Where(x=>x.Field is 791 or 1145 && trades.Contains(x.Parent)).GroupBy(x=>x.Child))
        {
            if(group.Key==item.BasisId)throw new DocumentRuleException("Сначала снимите соответствующую реализацию.");
            if(group.All(x=>x.Parent==item.BasisId))remove.Add(group.Key);
        }
        foreach(var group in links.DeclaredBases.GroupBy(x=>x.FieldId!.Value))
        {
            if(!group.Any(x=>remove.Contains(x.BasisId)))continue;
            links=links.Set(group.Key,[..group.Where(x=>!remove.Contains(x.BasisId)).Select(x=>new BasisChoice(x.BasisId,x.BasisType))]);
        }
        return links;
    }

    /// <summary>Один расчёт для экрана и повторной проверки в архиве.</summary>
    public async Task<DocumentContent<T>> Recalculate<T>(DocumentContent<T> input,CancellationToken ct) where T:Payment
    {
        var ids=input.Links.DeclaredBases.Select(x=>x.BasisId).Distinct().ToArray();
        if(ids.Length==0)return input with {Body=input.Body with {Rate=1}};
        await sources.Actor.CurrentAsync(ct);
        var facts=await sources.Archive.QueryRequiredAsync<Fact>(SQLQueries.PaymentBasisFacts,new {ids},ct);
        var value=await Coefficient(input,facts.ToDictionary(x=>x.Id),async (code,day)=>
            (await sources.Archive.QueryRequiredAsync<decimal?>(SQLQueries.PaymentRate,new {code,date=day.ToDateTime(default)},ct)).SingleOrDefault());
        return input with {Body=input.Body with {Rate=value}};
    }

    private static async Task<decimal> Coefficient<T>(DocumentContent<T> input,Dictionary<int,Fact> facts,
        Func<string,DateOnly,Task<decimal?>> rate) where T:Payment
    {
        Fact? First(params int[] fields)
        {
            var link=input.Links.DeclaredBases.FirstOrDefault(x=>fields.Contains(x.FieldId!.Value));
            return link==null?null:facts.GetValueOrDefault(link.BasisId)??throw new DocumentConflictException();
        }
        var paid=PaymentRules.Day(input.Body,input.Header.Date);
        var contract=First(451,463,783);
        var appendix=First(452,490,786);
        var bill=First(494,673);
        var sale=First(1623,1628);
        var coefficient=1m;
        foreach(var item in new[]{contract,appendix})
        {
            if(item?.Units!=true)continue;
            coefficient=await PaymentFormula.Calculate(item.Formula,paid,sale==null?null:DateOnly.FromDateTime(sale.Stamp),
                bill==null?null:DateOnly.FromDateTime(bill.Stamp),rate);
        }
        return input.Body is PaymentOrder?coefficient:1m;
    }

    internal static async Task Verify<T>(DbConnection db,DbTransaction tx,DocumentContent<T> input,CancellationToken ct) where T:Payment
    {
        var links=input.Links.DeclaredBases.ToArray();
        if(links.Length==0)return;
        var ids=links.Select(x=>x.BasisId).Distinct().ToArray();
        if(ids.Length>900)throw new DocumentRuleException("Слишком много оснований.");
        var facts=(await db.QueryWithSqlContextAsync<Fact>(new(SQLQueries.PaymentBasisFacts,new {ids},tx,cancellationToken:ct))).ToDictionary(x=>x.Id);
        if(links.Any(x=>!facts.TryGetValue(x.BasisId,out var row) || row.Kind!=x.BasisType))
            throw new DocumentRuleException("Доступна только часть оснований.");
        var first=links.GroupBy(x=>x.FieldId).Select(x=>x.First());
        var paid=PaymentRules.Day(input.Body,input.Header.Date);
        if(first.Any(x=>x.FieldId is 50 or 492 or 451 or 463 or 783 or 452 or 490 or 786 or 494 or 673 &&
            DateOnly.FromDateTime(facts[x.BasisId].Stamp)>paid))throw new DocumentRuleException("Дата оплаты раньше основания.");
        var memos=links.Where(x=>x.FieldId is 50 or 492).Select(x=>facts[x.BasisId]).ToArray();
        if(memos.Length>1 && (memos.Any(x=>x.Amount==null) || memos.Sum(x=>x.Amount)!=input.Body.Amount))
            throw new DocumentRuleException("Сумма оплаты не совпадает с суммой служебных записок.");
        var contract=links.SingleOrDefault(x=>x.FieldId is 451 or 463 or 783);
        var appendix=links.SingleOrDefault(x=>x.FieldId is 452 or 490 or 786);
        var edges=(await db.QueryWithSqlContextAsync<Edge>(new(SQLQueries.PaymentEdges,new {ids},tx,cancellationToken:ct))).ToArray();
        if(appendix!=null && (contract==null || !edges.Contains(new Edge(contract.BasisId,appendix.BasisId,677))))
            throw new DocumentRuleException("Выберите прямое приложение указанного договора.");
        if(contract!=null && contract.BasisType is (>=2300 and <=2313) or 2340)
        {
            var c=facts[contract.BasisId];
            if(c.Body==null || c.Mode==1 && appendix==null || c.Mode==2 && input.Body is not MemorialOrder && !links.Any(x=>x.FieldId is 494 or 673))
                throw new DocumentRuleException("Проверьте детализацию расчётов по договору, приложение и счёт.");
        }
        if(input.Links.Removed.Any(x=>x.FieldId is 1626 or 1627 or 1629 or 1630 &&
            edges.Any(e=>e.Child==x.BasisId && e.Field is 791 or 1145 && ids.Contains(e.Parent))))
            throw new DocumentRuleException("Связь с реализацией не снята.");
        var value=await Coefficient(input,facts,async (code,day)=>
            (await db.QueryWithSqlContextAsync<decimal?>(new(SQLQueries.PaymentRate,new {code,date=day.ToDateTime(default)},tx,cancellationToken:ct))).SingleOrDefault());
        if(input.Body.Rate!=value)throw new DocumentRuleException("Курс изменился. Повторите расчёт.");
    }
}
