using System.Collections.Immutable;

namespace Clayzor.Lib.Entities.Documents.SZ;

/// <summary>Проверенная денежная часть основания в текущем вводе. Ключи строк создаются родительской секцией.</summary>
public sealed record BasisEffect(int Id,decimal Gross,ImmutableArray<DocumentRow<Allocation>> Rows)
{
    /// <summary>Порядок до снятия сохранённых строк с учётом уже выполненной ручной сортировки.</summary>
    public ImmutableArray<Guid> PreviousOrder {get;init;}=[];
    /// <summary>Состав на момент выбора, включая валютную форму без секции НДС.</summary>
    public ImmutableArray<Allocation> SourceLines {get;init;}=[];
    /// <summary>Какие фактуры ещё используют вклад. У прямого выбора не заполняется.</summary>
    public ImmutableHashSet<int>? Invoices {get;init;}
}

/// <summary>Изменения одной связи и суммы, подготовленные до смены ввода редактора.</summary>
public static class Settlement
{
    /// <summary>Равные стороны означают обычную оплату. Скрытые слоты меняются только при явном выборе.</summary>
    public static Commercial Party(Commercial body,bool payer,int? id)
    {
        if(payer)return body with {Payer=id,PayerFor=body.PayerFor==null || body.PayerFor==body.Payer?id:body.PayerFor};
        return body with {Recipient=id,RecipientFor=body.RecipientFor==null || body.RecipientFor==body.Recipient?id:body.RecipientFor};
    }

    /// <summary>Единственная бюджетная строка следует за суммой, многопозиционный ручной ввод остаётся прежним.</summary>
    public static DocumentSections WithTotal(DocumentSections sets,decimal? total)
    {
        if(total is not >0)return sets;
        var budget=sets.Get<Allocation>("budget");
        if(budget.Rows.Length!=1)return sets;
        var row=budget.Rows[0];
        return row.Data.Amount==total?sets:sets.With(budget.Update(row.LocalId,row.Data with {Amount=total.Value}));
    }

    /// <summary>Применяет подтверждённый вклад только один раз. Не объединяет ручные строки с импортом.</summary>
    public static (DocumentContent<T> Data,BasisEffect? Effect) Add<T>(DocumentContent<T> input,int field,
        Choice source,IReadOnlyList<Allocation> lines) where T:Memo
    {
        if(input.Body is not Commercial party || source.Kind is not (2283 or 2078 or 2145 or 2176))
            throw new DocumentRuleException("Не подтверждён тип денежного основания.");
        var existing=input.Links.Items.Where(x=>x.FieldId==field).ToArray();
        if(existing.Any(x=>x.BasisId==source.Id))return (input,null);
        if(source.Currency<=0 || party.Currency!=null && party.Currency!=source.Currency ||
           source.Manager<=0 || source.Other<=0 || (party.RecipientFor??party.Recipient) is int r && r!=source.Manager ||
           (party.PayerFor??party.Payer) is int p && p!=source.Other)
            throw new DocumentRuleException("Валюта или стороны основания отличаются от условий платежа.");
        if(lines.Count==0 || lines.Any(x=>x.Amount<=0 || x.Item<=0 || x.Tax<0 || x.Tax>x.Amount))
            throw new DocumentRuleException("Не подтверждён состав основания.");
        var gross=lines.Sum(x=>x.Amount);
        if(source.Amount!=null && source.Amount!=gross)throw new DocumentRuleException("Сумма основания отличается от итога строк.");
        var links=input.Links.Set(field,[..existing.Select(x=>new BasisChoice(x.BasisId,x.BasisType)),new(source.Id,source.Kind)]);
        var sets=input.Sections;
        var added=ImmutableArray<DocumentRow<Allocation>>.Empty;
        if(party is not CurrencyTransfer)
        {
            var vat=sets.Get<Allocation>("vat");
            var first=vat.Rows.Length;
            foreach(var value in lines)vat=vat.Add(value);
            added=vat.Rows[first..];
            sets=sets.With(vat);
        }
        var effect=new BasisEffect(source.Id,gross,added){SourceLines=[..lines]};
        var body=(T)(Memo)(party with {Amount=(party.Amount??0)+gross,Currency=source.Currency,
            Payer=party.Payer??source.Other,Recipient=party.Recipient??source.Manager,
            Effects=(party.Effects??ImmutableDictionary<int,BasisEffect>.Empty).Add(effect.Id,effect)});
        return (input with {Body=Rate(body,sets),Links=links,Sections=WithTotal(sets,body.Amount)},effect);
    }

    /// <summary>Возвращает только собственный вклад. После ручной правки требуется явная сверка.</summary>
    public static DocumentContent<T> Remove<T>(DocumentContent<T> input,int field,BasisEffect effect) where T:Memo
    {
        var existing=input.Links.Items.Where(x=>x.FieldId==field).ToArray();
        var link=existing.SingleOrDefault(x=>x.BasisId==effect.Id);
        if(link==null)return input;
        if(link.Id!=0 || input.Body is not Commercial {Effects:{} effects} party ||
           !effects.TryGetValue(effect.Id,out var own) || own.Gross!=effect.Gross || effect.Gross<=0 ||
           effect.Rows.IsDefault || !own.Rows.SequenceEqual(effect.Rows) ||
           party is not CurrencyTransfer && (effect.Rows.Sum(x=>x.Data.Amount)!=effect.Gross ||
                effect.Rows.Any(x=>x.Id!=null || x.Section!="vat" || x.DocumentId!=input.Links.DocumentId)) ||
           party is CurrencyTransfer && !effect.Rows.IsEmpty ||
           party.Amount==null || party.Amount<effect.Gross)throw new DocumentConflictException();
        var sets=input.Sections;
        if(!effect.Rows.IsEmpty)
        {
            var vat=sets.Get<Allocation>("vat");
            foreach(var row in effect.Rows)
            {
                if(!vat.Rows.Contains(row)) throw new DocumentConflictException();
                vat=vat.Remove(row.LocalId);
            }
            sets=sets.With(vat);
        }
        var links=input.Links.Set(field,[..existing.Where(x=>x.BasisId!=effect.Id).Select(x=>new BasisChoice(x.BasisId,x.BasisType))]);
        var body=(T)(Memo)(party with {Amount=party.Amount-effect.Gross,Effects=effects.Count==1?null:effects.Remove(effect.Id)});
        return input with {Body=Rate(body,sets),Links=links,Sections=WithTotal(sets,body.Amount)};
    }

    /// <summary>Автозаполнение только при однозначных ставках и подтверждённом распределении.</summary>
    public static Allocation[] ContractVat(Choice[] lines,Choice[] rates,decimal gross)
    {
        if(lines.Length==0 || gross<=0 || lines.Length>1 && (lines.Any(x=>x.Amount is not >0) ||
            lines.Sum(x=>x.Amount)!=gross))return [];
        var result=new List<Allocation>();
        foreach(var line in lines)
        {
            var options=rates.Where(x=>x.Fraction==line.Fraction).ToArray();
            if(options.Length!=1 || options[0].Id<=0)return [];
            var amount=lines.Length==1?gross:line.Amount!.Value;
            if(decimal.Round(amount,2)!=amount)return [];
            result.Add(new(options[0].Id,amount,SzRules.Included(amount,line.Fraction)));
        }
        return [..result];
    }

    /// <summary>Согласует единственную ставку с составом. Самостоятельной секции НДС у валютной оплаты нет.</summary>
    public static T Rate<T>(T body,DocumentSections sets) where T:Memo
    {
        if(body is CurrencyTransfer)return body;
        var rows=sets.Get<Allocation>("vat").Rows;
        int? item=rows.Length==1?rows[0].Data.Item:null;
        return (T)(Memo)(body is Domestic x?x with {Vat=item}:((Correspondent)(Memo)body) with {Vat=item});
    }

    /// <summary>Назначение собирается из проверенных номеров и дат. Служебные ID в текст не попадают.</summary>
    public static string Purpose(IEnumerable<Choice> source,bool english,decimal? vat)
    {
        static int Rank(Choice d)=>d.Kind switch {2070 or 2071 or 2283 or 2284=>0,2110 or 2324=>2,2111 or 2280=>3,_=>1};
        var documents=source.DistinctBy(x=>x.Id).Where(x=>x.Kind!=2372 && !(x.Kind==2303 && x.Special is >0)).OrderBy(Rank);
        var lines=new List<string>();
        foreach(var document in documents)
        {
            string caption=Rank(document) switch
            {
                0=>english?"invoice":"счёт",
                2=>english?"enclosure":"приложение",
                3=>english?"agreement":"соглашение",
                _ when document.Kind is 2078 or 2145=>english?"delivery":"реализация",
                _ when !english=>"договор",
                _=>document.Kind switch
                {
                    2300=>"supply contract",2301=>"commission agreement",2304=>"service agreement",
                    2305=>"contract of sale",2306=>"lease agreement",2307=>"agency agreement",
                    2308=>"storage agreement",2309=>"forwarding agreement",2310=>"carriage agreement",
                    2311=>"processing agreement",2312 or 2313=>"loan agreement",2340=>"credit agreement",
                    2341=>"assignment agreement",2342=>"bank guarantee",_=>"contract"
                }
            };
            var number=document.Number==""?"":(english?" No. ":" № ")+document.Number;
            var date=document.Stamp is DateTime stamp?(english?" dated ":" от ")+stamp.ToString("dd.MM.yyyy"):"";
            lines.Add(caption+number+date);
        }
        var result=english?"Payment":"Оплата";
        if(lines.Count!=0)result+=(english?" under ":" по ")+string.Join(", ",lines);
        if(!english)result+=vat.HasValue?$", в том числе НДС {vat:N2}":", без НДС";
        return result;
    }

    /// <summary>Остаток после завершённых документов, с учётом обратных платежей.</summary>
    public static decimal Balance(decimal amount,int recipient,IEnumerable<Choice> transfers,int? requiredCurrency=null)
    {
        var balance=amount;
        foreach(var x in transfers.Where(x=>x.Manager==2).DistinctBy(x=>x.Id))
        {
            if(x.Other<=0 || x.Bank<=0)
                throw new DocumentRuleException("Не подтверждены стороны завершённой операции.");
            if(x.Other!=recipient && x.Bank!=recipient)continue;
            if(requiredCurrency!=null && (requiredCurrency<=0 || x.Currency!=requiredCurrency || x.Fraction!=1))
                throw new DocumentRuleException("Валюты завершённого перевода и суммы записки не совпадают.");
            if(x.Amount==null || x.Fraction is not >0)throw new DocumentRuleException("Не подтверждена сумма или курс операции.");
            balance+=(x.Other==recipient?-1:1)*x.Amount.Value/x.Fraction.Value;
        }
        return Math.Abs(balance)>.1m?balance:0;
    }

    /// <summary>Дата для выбора применимых ставок.</summary>
    public static DateOnly VatDate(DateOnly document,DateOnly due,IEnumerable<Choice> bases) =>
        bases.Where(x=>x.Kind is 2283 or 2070 or 2078 or 2145 or 2176 or 2077 && x.Stamp.HasValue)
            .Select(x=>DateOnly.FromDateTime(x.Stamp!.Value)).Append(document>due?document:due).Min();

    /// <summary>Предупреждения о дате независимы от окончания документа.</summary>
    public static IEnumerable<string> Warnings(DateOnly date,DateOnly due,DateTime now,bool finished,bool? working)
    {
        var today=DateOnly.FromDateTime(now);
        if(!finished && (due<today || due==today && now.Hour>=18))yield return "Срок платежа истёк.";
        if(due<date)yield return "Дата платежа раньше даты документа.";
        if(working==false)yield return "Платёж назначен на нерабочий день.";
    }

    /// <summary>Исторический порог сравнивается по округлённым рублёвым эквивалентам.</summary>
    public static bool Passport(int from,int to,bool project,decimal amount,decimal rate,decimal usd)
    {
        if(from<=0 || to<=0 || rate<=0 || usd<=0)throw new DocumentRuleException("Не подтверждены территории или курс.");
        return (from==188 && to!=188 || from!=188 && to==188 && project) &&
            decimal.Round(amount*rate,2,MidpointRounding.AwayFromZero)>decimal.Round(50000*usd,2,MidpointRounding.AwayFromZero);
    }
}
