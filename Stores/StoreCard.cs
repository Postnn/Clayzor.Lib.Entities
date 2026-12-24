using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;

namespace Clayzor.Lib.Entities.Stores;

/// <summary>Снимок карточки. Обе границы включительны. Нулевые коды нормализуются только при отправке.</summary>
public sealed record StoreCard
{
    /// <summary>Код склада.</summary>
    public int Id {get;init;}
    /// <summary>Тип склада.</summary>
    public int? Type {get;init;}
    /// <summary>Место хранения.</summary>
    public int? Storage {get;init;}
    /// <summary>Хранитель или банк.</summary>
    public int? Keeper {get;init;}
    /// <summary>Распорядитель.</summary>
    public int? Manager {get;init;}
    /// <summary>Подразделение распорядителя.</summary>
    public int? Department {get;init;}
    /// <summary>Договор.</summary>
    public int? Agreement {get;init;}
    /// <summary>Ресурс или валюта.</summary>
    public int? Resource {get;init;}
    /// <summary>Название или номер.</summary>
    public string? Name {get;init;}
    /// <summary>Международный номер.</summary>
    public string? Iban {get;init;}
    /// <summary>Филиал банка.</summary>
    public string? Branch {get;init;}
    /// <summary>Примечание.</summary>
    public string? Note {get;init;}
    /// <summary>Первый день действия.</summary>
    public DateTime? Start {get;init;}
    /// <summary>Последний день действия.</summary>
    public DateTime? End {get;init;}
    /// <summary>Автор изменения.</summary>
    public int? Editor {get;init;}
    /// <summary>Момент изменения записи.</summary>
    public DateTime? Stamp {get;init;}
    /// <summary>Явный признак неизвестного номера.</summary>
    public bool Unknown {get;init;}
    /// <summary>Подпись для одного результата.</summary>
    public string Caption=>Unknown && Id>0?$"Счёт #{Id} (номер неизвестен)":string.Join("/",new[]{Name,Iban}.Where(x=>!string.IsNullOrWhiteSpace(x)));

    /// <summary>Чтение через представление текущего сотрудника. Нет перехода в создание при отказе.</summary>
    public static async Task<StoreCard> ReadAsync(DbManager persons,Employee actor,int id,CancellationToken token)
    {
        if(id<=0 || actor.Id<=0) throw new UnauthorizedAccessException();
        var rows=await persons.QueryRequiredAsync<StoreCard>(SQLQueries.StoreCardRead,new{Id=id},token);
        token.ThrowIfCancellationRequested();
        var card=rows.SingleOrDefault();
        if(card?.Id!=id) throw new UnauthorizedAccessException("Склад отсутствует или недоступен.");
        return card.Decode();
    }

    internal StoreCard Decode()=>Name==new string('_',21)?this with{Unknown=true,Name="",Iban=""}:this;
}
