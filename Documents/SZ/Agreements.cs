namespace Clayzor.Lib.Entities.Documents.SZ;

/// <summary>Проверенные варианты заполнения по выбранному договору и его приложениям.</summary>
public static class Agreements
{
    /// <summary>Для одного действующего договора и приложения используем проверенные стороны, счёт и паспорт.</summary>
    public static async Task<DocumentContent<T>> CompleteAsync<T>(DocumentContent<T> input,DocumentDefinition<T> definition,
        ISzDirectory directory,Choice? selected,Func<string,Task<bool>> confirm,CancellationToken ct) where T:Memo
    {
        if(input.Body is not Commercial party)return input;
        var day=party.Due??input.Header.Date;
        var type=definition.Map.Type;
        var field=definition.Bases.Single(x=>x.FieldId is 63 or 549 or 175).FieldId;
        var passport=definition.Bases.Single(x=>x.FieldId is 676 or 551 or 186).FieldId;
        var links=input.Links;
        var id=links.Items.SingleOrDefault(x=>x.FieldId==field)?.BasisId;
        if(id==null && selected is {Kind:2078 or 2283 or 2324,AgreementId:>0})
            id=selected.AgreementId;
        if(id==null)
        {
            if(selected?.Kind==2324)throw new DocumentRuleException("Не подтверждён договор приложения.");
            return input;
        }
        async Task<Choice> Require(int key,int document)
        {
            var rows=await directory.Find(new("basis",day,key,Other:type),"",document,ct);
            if(rows.Length!=1 || rows[0].Id!=document || rows[0].MissingBody)
                throw new DocumentRuleException("Документ недоступен или нет данных электронной формы.");
            return rows[0];
        }
        var contract=await Require(field,id.Value);
        if(contract.Manager<=0 || contract.Other<=0)throw new DocumentRuleException("Не определены стороны договора.");
        if(party.Payer==null && party.PayerFor==null)
        {
            if(await directory.Find(new("person",day,Payer:true),"",contract.Other,ct) is not [{Verified:true}])
                throw new DocumentRuleException("Плательщик договора не подтверждён.");
            party=Settlement.Party(party,true,contract.Other);
        }
        if(party.Recipient==null && party.RecipientFor==null)
        {
            if(await directory.Find(new("person",day),"",contract.Manager,ct) is not [{Verified:true}])
                throw new DocumentRuleException("Получатель договора не подтверждён.");
            party=Settlement.Party(party,false,contract.Manager);
        }
        SzRules.RequireAgreement(party,day,contract);
        if(!links.Items.Any(x=>x.FieldId==field))
            links=links.Set(field,new BasisChoice(contract.Id,contract.Kind));
        if(party.Currency==null && contract.Currency>0)party=party with {Currency=contract.Currency};
        var accounts=new HashSet<int>();
        foreach(var link in links.Items.Where(x=>x.BasisType==2324 && x.FieldId!=null))
        {
            var item=await Require(link.FieldId!.Value,link.BasisId);
            SzRules.RequireAttachment(party,day,id,item);
            if(item.Bank>0)accounts.Add(item.Bank);
        }
        var suggested=accounts.Count==1?accounts.Single():accounts.Count==0?contract.Bank:0;
        var payment=party is CurrencyTransfer fx?fx.PaymentCurrency:183;
        if(suggested>0 && suggested!=party.Account && payment is >0 && party.Recipient is >0)
        {
            var filter=new SzFilter("account",day,party.Recipient,payment,Kind:payment==183?1:2)
                {BankArea=type==2294?1:type==2327?-1:0};
            var account=(await directory.Find(filter,"",suggested,ct)).SingleOrDefault();
            if(account!=null && account.Manager==party.Recipient && account.Currency==payment &&
                SzRules.Route(account.Currency,account.Country)==type &&
                (party.Account==null || await confirm($"Заменить счёт получателя на {account.Title}?")))
            {
                if((await directory.Find(filter,"",suggested,ct)).SingleOrDefault() is not {} actual ||
                    actual.Bank!=account.Bank || actual.Id!=account.Id || actual.Manager!=account.Manager ||
                    actual.Currency!=account.Currency || actual.Country!=account.Country)throw new DocumentConflictException();
                party=party with {Account=actual.Id};
                if(party is Correspondent c)party=c with {CorrespondentAccount=null};
                if(party is CurrencyTransfer other)party=other with {CorrespondentAccount=null};
            }
        }
        var oldPassport=links.Items.SingleOrDefault(x=>x.FieldId==passport && x.BasisType==2166);
        if(oldPassport!=null &&
           (await directory.Find(new("passports",day,id),"",oldPassport.BasisId,ct)).Length!=1)
        {
            if(!await confirm("Паспорт сделки не относится к новому договору. Снять прежнюю связь и проверить новый паспорт?"))
                throw new DocumentRuleException("Договор не заменён. Проверьте прежний паспорт сделки.");
            links=links.Set(passport);
        }
        if(!links.Items.Any(x=>x.FieldId==passport))
        {
            var choices=await directory.Find(new("passports",day,id),"",null,ct);
            if(choices is [{Kind:2166,Id:>0} one])
            {
                var approved=await Require(passport,one.Id);
                if(approved.Kind!=2166)throw new DocumentConflictException();
                links=links.Set(passport,new BasisChoice(approved.Id,approved.Kind));
            }
        }
        ct.ThrowIfCancellationRequested();
        return input with {Body=(T)(Memo)party,Links=links};
    }

    /// <summary>Предупреждения об условиях договора не создают собственных разрешений и подписей.</summary>
    public static IEnumerable<string> Warnings(Choice? contract,IEnumerable<Choice> bases)
    {
        var items=bases.DistinctBy(x=>x.Id).ToArray();
        if(contract?.ByApplication==true && !items.Any(x=>x.Kind==2324 && x.AgreementId==contract.Id))
            yield return "По этому договору расчёты ведутся по приложениям. Укажите приложение.";
        foreach(var item in items)
        {
            if(item.CuratorSigned==false)yield return $"Реализация № {item.Id} не подписана куратором договора.";
            if(item.AgreementId!=null && contract!=null && item.AgreementId!=contract.Id)
                yield return $"Основание № {item.Id} относится к другому договору.";
            if(item.MissingBody)yield return $"Электронная форма основания № {item.Id} недоступна.";
        }
    }
}
