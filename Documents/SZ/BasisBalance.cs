namespace Clayzor.Lib.Entities.Documents.SZ;

/// <summary>Сверка оснований с уже проведёнными оплатами. Не присваивает сумму и ничего не записывает.</summary>
public static class BasisBalance
{
    private static bool Sale(int kind)=>kind is 2078 or 2145 or 2176;
    private static bool Bill(int kind)=>kind is 2283 or 2284;
    private static bool Transfer(int kind)=>kind is 2066 or 2259;

    /// <summary>Обходит связанные оплаты и реализации с защитой от повторного счёта.</summary>
    public static async Task<string[]> CompareAsync(Commercial body,DocumentLinks links,DateOnly date,
        ISzDirectory directory,CancellationToken ct)
    {
        if(body.Amount is not decimal memo || body.Currency is not int currency)return [];
        var notes=new List<string>();
        var contract=links.DeclaredBases.SingleOrDefault(x=>x.FieldId is 63 or 175 or 549);
        var selected=links.DeclaredBases.Where(x=>x.FieldId is 74 or 176 or 550 && (Sale(x.BasisType) || Bill(x.BasisType)))
            .Select(x=>x.BasisId).Distinct().ToArray();
        if(contract!=null)
        {
            var fees=await directory.Find(new("fee",date,contract.BasisId),"",null,ct);
            if(fees is [{Amount:decimal fee}] && fee!=memo)
                notes.Add($"Абонентская плата по договору {fee:N2} отличается от суммы записки.");
            else if(fees.Length>1)notes.Add("В договоре несколько вариантов абонентской платы.");
        }
        if(selected.Length==0)return [..notes];
        var documents=new Dictionary<int,Choice>();
        var neighbours=new List<(int Source,int Target)>();
        var seen=new HashSet<int>();
        var pending=selected;
        while(pending.Length!=0)
        {
            ct.ThrowIfCancellationRequested();
            if(seen.Count+pending.Length>1000)throw new DocumentRuleException("Слишком много связанных оснований. Сверьте оплаты вручную.");
            seen.UnionWith(pending);
            var rows=await directory.Find(new SzFilter("cash-flow",date,Other:links.DocumentId)
                {Members=pending},"",null,ct);
            foreach(var x in rows)
            {
                if(x.Special==1)
                {
                    if(!seen.Contains(x.Other))throw new DocumentConflictException();
                    neighbours.Add((x.Other,x.Id));
                    continue;
                }
                if(x.Id<=0 || x.MissingBody || x.Amount==null || x.Currency!=currency)
                    throw new DocumentRuleException("Суммы оснований и оплат нельзя сопоставить. Проверьте доступ, данные форм и валюты.");
                if(x.Other!=0)
                {
                    if(!seen.Contains(x.Other))throw new DocumentConflictException();
                    neighbours.Add((x.Other,x.Id));
                }
                if(documents.TryGetValue(x.Id,out var prior) &&
                    (prior.Kind!=x.Kind || prior.Amount!=x.Amount || prior.Currency!=x.Currency))
                    throw new DocumentConflictException();
                documents[x.Id]=x;
            }
            if(pending.Any(key=>!documents.ContainsKey(key)))
                throw new DocumentRuleException("Не все основания доступны для сверки.");
            pending=[..documents.Keys.Where(id=>!seen.Contains(id))];
        }
        var omit=neighbours.Where(pair=>documents.TryGetValue(pair.Target,out var other) && Sale(documents[pair.Source].Kind) && Bill(other.Kind))
            .Select(pair=>pair.Source).ToHashSet();
        var sum=documents.Values.Where(x=>(Sale(x.Kind)||Bill(x.Kind)) && !omit.Contains(x.Id)).Sum(x=>x.Amount!.Value);
        var paid=documents.Values.Where(x=>Transfer(x.Kind)).Sum(x=>x.Amount!.Value);
        var due=sum-paid;
        if(due>memo && contract!=null)
        {
            var advances=(await directory.Find(new("advances",date,contract.BasisId,Other:links.DocumentId),"",null,ct))
                .Where(x=>!documents.ContainsKey(x.Id)).DistinctBy(x=>x.Id).ToArray();
            if(advances.Any(x=>x.Id<=0 || x.MissingBody || x.Currency!=currency || x.Amount==null))
                throw new DocumentRuleException("Не подтверждены сумма или валюта аванса.");
            var advance=advances.Sum(x=>x.Amount!.Value);
            if(due-memo==advance)due-=advance;
        }
        if(due>memo)notes.Add($"По основаниям осталось распределить {due-memo:N2}.");
        if(due<memo)notes.Add($"Сумма записки превышает остаток по основаниям на {memo-due:N2}.");
        return [..notes];
    }
}
