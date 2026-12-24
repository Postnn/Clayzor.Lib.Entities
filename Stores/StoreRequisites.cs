using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;

namespace Clayzor.Lib.Entities.Stores;

/// <summary>Действующая версия карточки лица.</summary>
public sealed record RequisitePerson
{
    /// <summary>Код лица.</summary>
    public int Id {get;init;}
    /// <summary>Имя на русском.</summary>
    public string? Ru {get;init;}
    /// <summary>Имя латиницей.</summary>
    public string? En {get;init;}
    /// <summary>Юридический адрес.</summary>
    public string? Addr {get;init;}
    /// <summary>Адрес латиницей.</summary>
    public string? AddrEn {get;init;}
    /// <summary>ИНН.</summary>
    public string? Inn {get;init;}
    /// <summary>ОГРН.</summary>
    public string? Ogrn {get;init;}
    /// <summary>КПП.</summary>
    public string? Kpp {get;init;}
}

/// <summary>Счёт и доступное банковское превью.</summary>
public sealed record RequisiteAccount
{
    /// <summary>Код склада.</summary>
    public int Id {get;init;}
    /// <summary>Код распорядителя.</summary>
    public int Manager {get;init;}
    /// <summary>Тип счёта.</summary>
    public int Kind {get;init;}
    /// <summary>Код ресурса.</summary>
    public int Currency {get;init;}
    /// <summary>Название валюты.</summary>
    public string? CurrencyName {get;init;}
    /// <summary>Номер.</summary>
    public string? Name {get;init;}
    /// <summary>Международный номер.</summary>
    public string? Iban {get;init;}
    /// <summary>Код банка.</summary>
    public int Bank {get;init;}
    /// <summary>Банк на русском.</summary>
    public string? Ru {get;init;}
    /// <summary>Банк латиницей.</summary>
    public string? En {get;init;}
    /// <summary>Адрес банка.</summary>
    public string? Addr {get;init;}
    /// <summary>Адрес банка латиницей.</summary>
    public string? AddrEn {get;init;}
    /// <summary>БИК.</summary>
    public string? Bic {get;init;}
    /// <summary>Корреспондентский счёт.</summary>
    public string? Corr {get;init;}
    /// <summary>Международный код.</summary>
    public string? Swift {get;init;}
    /// <summary>Без HTML и без выдуманной транслитерации.</summary>
    public string Preview(bool english)=>string.Join(" · ",new[]{Name,Iban,english?En:Ru,english?AddrEn:Addr,
        english?Swift:Bic,english?null:Corr}.Where(x=>!string.IsNullOrWhiteSpace(x)));
}

/// <summary>Лицо с правом первой подписи.</summary>
public sealed record RequisiteSigner
{
    /// <summary>Код потомка.</summary>
    public int Id {get;init;}
    /// <summary>Подпись лица.</summary>
    public string? Name {get;init;}
    /// <summary>Единственная должность либо отсутствие однозначного значения.</summary>
    public string? Post {get;init;}
}

/// <summary>Одинаковая область выбора при открытии и при повторной проверке печати.</summary>
public sealed record StoreRequisites(RequisitePerson Person,RequisiteAccount[] Accounts,RequisiteSigner[] Signers)
{
    /// <summary>Чтение на разрешённую дату через DS_person.</summary>
    public static async Task<StoreRequisites> ReadAsync(DbManager persons,Employee actor,int person,DateOnly day,CancellationToken token)
    {
        if(person<=0 || actor.Id<=0) throw new UnauthorizedAccessException();
        var args=new{Person=person,Day=day.ToDateTime(TimeOnly.MinValue)};
        var rows=(await persons.QueryRequiredAsync<RequisitePerson>(SQLQueries.StoreRequisitesPerson,args,token)).ToArray();
        if(rows.Length!=1 || rows[0].Id!=person) throw new UnauthorizedAccessException("Нет действующих реквизитов.");
        var accounts=await persons.QueryRequiredAsync<RequisiteAccount>(SQLQueries.StoreRequisitesAccounts,args,token);
        var signers=await persons.QueryRequiredAsync<RequisiteSigner>(SQLQueries.StoreRequisitesSigners,args,token);
        token.ThrowIfCancellationRequested();
        return new(rows[0],accounts.Where(x=>x.Manager==person && x.Bank>0 && x.Id>0 && x.Currency>0 &&
            (x.Kind is 2 or 3 || x.Kind is 1 or 8 && x.Currency==183)).GroupBy(x=>x.Id)
            .Where(x=>x.Count()==1).Select(x=>x.Single()).ToArray(),signers.Where(x=>x.Id>0).ToArray());
    }
}
