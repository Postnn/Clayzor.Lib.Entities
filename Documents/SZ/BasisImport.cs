using System.Collections.Immutable;

namespace Clayzor.Lib.Entities.Documents.SZ;

/// <summary>Подготовка всего состава до передачи единственного изменения редактору.</summary>
public static class BasisImport
{
    /// <summary>Виды с переносом суммы и состава, включая разворачиваемую фактуру.</summary>
    public static bool Monetary(int kind)=>kind is 2283 or 2078 or 2145 or 2176 or 2070;

    /// <summary>Состав фактуры читается целиком. Недоступный элемент блокирует зависимое действие.</summary>
    internal static void RequireSources(IReadOnlyCollection<Choice> rows)
    {
        if(rows.Count==0 || rows.Any(x=>x.Id<=0 || x.Kind is not (2078 or 2145 or 2176)) ||
            rows.DistinctBy(x=>x.Id).Count()!=rows.Count)
            throw new DocumentRuleException("Не подтверждены все документы реализации счёта-фактуры.");
    }

    /// <summary>Проверяет доступ к каждому документу по правилам конкретного поля. Денежные эффекты не суммируются повторно.</summary>
    public static async Task<DocumentContent<T>> AddAsync<T>(DocumentContent<T> input,int type,int field,Choice selected,
        ISzDirectory directory,CancellationToken ct) where T:Memo
    {
        var day=input.Body.Due??input.Header.Date;
        var filter=new SzFilter("basis",day,field,Other:type);
        async Task<Choice> Read(int id,int kind)
        {
            var docs=await directory.Find(filter,"",id,ct);
            if(docs.Length!=1 || docs[0].Id!=id || docs[0].Kind!=kind || docs[0].MissingBody)
                throw new DocumentRuleException("Основание недоступно или не разрешено для этого поля.");
            return docs[0];
        }
        var document=await Read(selected.Id,selected.Kind);
        if(!Monetary(document.Kind))throw new DocumentRuleException("Документ не является денежным основанием.");
        if(input.Links.Items.Any(x=>x.BasisId==document.Id && (x.FieldId==field ||
            x.FieldId==null && document.Kind==2070)))return input;
        Choice[] sources=[document];
        if(document.Kind==2070)
        {
            sources=await directory.Find(new("invoice",day,document.Id),"",null,ct);
            RequireSources(sources);
        }
        var data=input;
        foreach(var reference in sources)
        {
            var doc=document.Kind==2070?await Read(reference.Id,reference.Kind):document;
            if(document.Kind==2070 && (document.Currency!=doc.Currency || document.Manager!=doc.Manager || document.Other!=doc.Other))
                throw new DocumentRuleException("У фактуры и реализации разные стороны или валюты.");
            var prior=data.Links.Items.SingleOrDefault(x=>x.FieldId==field && x.BasisId==doc.Id);
            if(prior!=null)
            {
                if(prior.BasisType!=doc.Kind)throw new DocumentConflictException();
                if(data.Body is Commercial {Effects:{} effects} && effects.TryGetValue(doc.Id,out var own) && own.Invoices is {} invoices)
                    data=Replace(data,own with {Invoices=invoices.Add(document.Id)});
                continue;
            }
            // Снятая в этом вводе архивная связь восстанавливается с прежними суммами и ключом.
            if(input.Links.Removed.Any(x=>x.FieldId==field && x.BasisId==doc.Id))
            {
                var old=data.Links.Items.Where(x=>x.FieldId==field).Select(x=>new BasisChoice(x.BasisId,x.BasisType));
                data=data with {Links=data.Links.Set(field,[..old,new(doc.Id,doc.Kind)])};
                if(data.Body is Commercial {RemovedEffects:{} removed} party && removed.TryGetValue(doc.Id,out var priorEffect))
                {
                    if(priorEffect.Id!=doc.Id || priorEffect.Gross!=doc.Amount || party.Amount==null ||
                       priorEffect.Gross<=0 || data.Body is not CurrencyTransfer &&
                        priorEffect.Rows.Sum(x=>x.Data.Amount)!=priorEffect.Gross)throw new DocumentConflictException();
                    var sets=data.Sections;
                    if(!priorEffect.Rows.IsEmpty)
                    {
                        var vat=sets.Get<Allocation>("vat");
                        foreach(var row in priorEffect.Rows)vat=vat.UndoRemoval(row,priorEffect.PreviousOrder);
                        sets=sets.With(vat);
                    }
                    var body=(T)(Memo)(party with {Amount=party.Amount+priorEffect.Gross,
                        RemovedEffects=removed.Count==1?null:removed.Remove(doc.Id)});
                    data=data with {Body=Settlement.Rate(body,sets),Sections=Settlement.WithTotal(sets,body.Amount)};
                }
                continue;
            }
            var parts=await Breakdown(data,day,doc,directory,ct);
            var (next,effect)=Settlement.Add(data,field,doc,parts);
            data=next;
            if(document.Kind==2070 && effect!=null)
                data=Replace(data,effect with {Invoices=ImmutableHashSet.Create(document.Id)});
        }
        ct.ThrowIfCancellationRequested();
        if(document.Kind!=2070)return data;
        var current=(Commercial)(Memo)data.Body;
        var linked=data.Links.Companion(field,new(document.Id,2070){Action=BasisAction.Attach});
        if(linked.Added.Any(x=>x.FieldId==null && x.BasisId==document.Id))
        {
            var graph=current.InvoiceSources??ImmutableDictionary<int,ImmutableArray<int>>.Empty;
            current=current with {InvoiceSources=graph.SetItem(document.Id,[..sources.Select(x=>x.Id).Order()])};
        }
        return data with {Links=linked,Body=(T)(Memo)current};
    }

    private static DocumentContent<T> Replace<T>(DocumentContent<T> input,BasisEffect effect) where T:Memo
    {
        var party=(Commercial)(Memo)input.Body;
        return input with {Body=(T)(Memo)(party with {Effects=party.Effects!.SetItem(effect.Id,effect)})};
    }

    /// <summary>Снимает только собственные новые начисления. Ручные и сохранённые значения остаются для сверки.</summary>
    public static DocumentContent<T> Detach<T>(DocumentContent<T> input,int field,int invoice) where T:Memo
    {
        if(input.Body is not Commercial party)throw new DocumentConflictException();
        var graph=party.InvoiceSources?.Remove(invoice);
        var data=input with {Links=input.Links.Companion(field,new(invoice,2070){Action=BasisAction.Detach}),
            Body=(T)(Memo)(party with {InvoiceSources=graph?.Count>0?graph:null})};
        // Даже если транспорт вернул снимок вместе с вводом, подтверждённые строки не принадлежат черновику.
        if(party.Effects==null || input.Links.Items.Any(x=>x.FieldId==null && x.BasisId==invoice && x.Id>0))return data;
        foreach(var effect in party.Effects.Values.Where(x=>x.Invoices?.Contains(invoice)==true))
        {
            var keep=effect.Invoices!.Remove(invoice);
            data=keep.IsEmpty?Settlement.Remove(data,field,effect):Replace(data,effect with {Invoices=keep});
        }
        return data;
    }

    /// <summary>Проверяет все реализации заново. Архив мог сохранить одинаковые суммы без признака ручного выбора.</summary>
    public static async Task<InvoiceRow[]> RemovableAsync<T>(DocumentContent<T> input,int type,int field,int invoice,
        ISzDirectory directory,CancellationToken ct) where T:Memo
    {
        var day=input.Body.Due??input.Header.Date;
        var docs=input.Links.Items.Where(x=>x.FieldId==null && x.BasisType==2070).ToArray();
        if(!docs.Any(x=>x.BasisId==invoice && x.Id>0))throw new DocumentConflictException();
        var protectedIds=new HashSet<int>();
        var candidates=new List<Choice>();
        foreach(var doc in docs)
        {
            var rows=await directory.Find(new("invoice",day,doc.BasisId),"",null,ct);
            RequireSources(rows);
            if(doc.BasisId==invoice)candidates.AddRange(rows);
            else foreach(var row in rows)protectedIds.Add(row.Id);
        }
        var result=new List<InvoiceRow>();
        var claimed=new HashSet<Guid>();
        foreach(var row in candidates.Where(x=>!protectedIds.Contains(x.Id)))
        {
            var value=(await directory.Find(new("basis",day,field,Other:type),"",row.Id,ct)).SingleOrDefault();
            if(value==null || value.Id!=row.Id || value.Kind!=row.Kind ||
               !input.Links.Items.Any(x=>x.BasisId==row.Id && x.FieldId==field && x.Id>0))throw new DocumentConflictException();
            var parts=await Breakdown(input,day,value,directory,ct);
            if(parts.Length==0 || parts.Any(x=>x.Amount<=0 || x.Item<=0) || value.Amount!=parts.Sum(x=>x.Amount))continue;
            var ids=new List<Guid>();
            if(input.Body is not CurrencyTransfer)
            {
                var lines=input.Sections.Get<Allocation>("vat").Rows;
                foreach(var part in parts)
                {
                    var found=lines.Where(x=>x.Data==part && x.Id!=null).ToArray();
                    if(found.Length==1)ids.Add(found[0].LocalId);
                }
                if(ids.Count!=parts.Length || ids.Any(x=>!claimed.Add(x)))continue;
            }
            result.Add(new(row.Id,value.Title,parts.Sum(x=>x.Amount),[..ids]));
        }
        return [..result];
    }

    /// <summary>Учитывает только отмеченные пользователем и повторно сверенные реализации.</summary>
    public static DocumentContent<T> RemoveSaved<T>(DocumentContent<T> input,int field,int invoice,
        IReadOnlyList<InvoiceRow> available,IReadOnlyCollection<int> selected) where T:Memo
    {
        if(!input.Links.Items.Any(x=>x.FieldId==null && x.BasisId==invoice && x.Id>0))throw new DocumentConflictException();
        var data=Detach(input,field,invoice);
        if(selected.Count==0)return data;
        var remove=available.Where(x=>selected.Contains(x.Id)).ToArray();
        if(remove.Length!=selected.Count || remove.Any(x=>x.Amount<=0 ||
            !input.Links.Items.Any(link=>link.FieldId==field && link.BasisId==x.Id && link.Id>0)))
            throw new DocumentConflictException();
        var amount=data.Body.Amount-remove.Sum(x=>x.Amount);
        if(amount is null or <0)throw new DocumentConflictException();
        var sets=data.Sections;
        var company=(Commercial)(Memo)data.Body;
        var removed=company.RemovedEffects??ImmutableDictionary<int,BasisEffect>.Empty;
        foreach(var item in remove)
        {
            ImmutableArray<DocumentRow<Allocation>> rows=[];
            if(data.Body is not CurrencyTransfer)
            {
                var vat=sets.Get<Allocation>("vat");
                rows=[..vat.Rows.Where(x=>item.Rows.Contains(x.LocalId))];
                if(rows.Length!=item.Rows.Length || rows.Sum(x=>x.Data.Amount)!=item.Amount)
                    throw new DocumentConflictException();
                foreach(var key in item.Rows)vat=vat.Remove(key);
                sets=sets.With(vat);
            }
            removed=removed.Add(item.Id,new(item.Id,item.Amount,rows)
            {
                PreviousOrder=rows.IsEmpty?[]:[..input.Sections.Get<Allocation>("vat").Rows.Select(x=>x.LocalId)]
            });
        }
        var direct=data.Links.Items.Where(x=>x.FieldId==field && !selected.Contains(x.BasisId));
        var body=(T)(Memo)(company with {Amount=amount,RemovedEffects=removed});
        return data with {Body=Settlement.Rate(body,sets),
            Sections=Settlement.WithTotal(sets,amount),Links=data.Links.Set(field,[..direct.Select(x=>new BasisChoice(x.BasisId,x.BasisType))])};
    }

    private static async Task<Allocation[]> Breakdown<T>(DocumentContent<T> data,DateOnly day,Choice doc,
        ISzDirectory directory,CancellationToken ct) where T:Memo
    {
        int? zero=null;
        if(doc.Kind==2176)
        {
            var rates=await directory.Find(new("vat",day,data.Body.Payer??doc.Other,Other:data.Body.Recipient??doc.Manager),"",null,ct);
            zero=rates.SingleOrDefault(x=>x.Fraction==0 && string.Concat(x.Title.Where(c=>!char.IsWhiteSpace(c)))=="0%")?.Id;
            if(zero==null)throw new DocumentRuleException("Не подтверждена нулевая ставка НДС.");
        }
        var parts=await directory.Find(new("breakdown",day,doc.Id,Other:zero,Kind:doc.Kind),"",null,ct);
        return [..parts.Select(x=>new Allocation(x.Id,x.Amount??0,x.Fraction))];
    }
}

/// <summary>Проверенный вариант снятия реализации при разборе сохранённой фактуры.</summary>
public sealed record InvoiceRow(int Id,string Name,decimal Amount,ImmutableArray<Guid> Rows);
