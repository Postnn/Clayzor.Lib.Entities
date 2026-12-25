using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;

namespace Clayzor.Lib.Entities.Stores;

/// <summary>Одна строка в области видимости DS_person. Коды GetInfo не зависят от наличия подписи лица.</summary>
public sealed class StoreSoapRow
{
    /// <summary>Код хранителя.</summary>
    public int? StoreKeeper {get;init;}
    /// <summary>Код распорядителя.</summary>
    public int? StoreManager {get;init;}
    /// <summary>Код типа.</summary>
    public int? StoreType {get;init;}
    /// <summary>Код ресурса.</summary>
    public int? StoreResource {get;init;}
    /// <summary>IBAN перед названием, varchar(100).</summary>
    public string? Caption {get;init;}
    /// <summary>Короткая подпись хранителя.</summary>
    public string? KeeperCaption {get;init;}
    /// <summary>Наличие строки видимого лица для контракта INNER JOIN.</summary>
    public int? VisibleKeeper {get;init;}
    /// <summary>Полная кличка без ограничения первой операции.</summary>
    public string? KeeperName {get;init;}
    /// <summary>Название без IBAN.</summary>
    public string? StoreName {get;init;}

    /// <summary>Отсутствие строки отличается от ошибки выполнения запроса.</summary>
    public static async Task<StoreSoapRow?> ReadAsync(DbManager persons,Employee actor,int id,CancellationToken token)
    {
        if(actor.Id<=0) throw new UnauthorizedAccessException();
        token.ThrowIfCancellationRequested();
        var rows=await persons.QueryRequiredAsync<StoreSoapRow>(SQLQueries.StoreSoapRead,new{Id=id},token);
        token.ThrowIfCancellationRequested();
        return rows.SingleOrDefault();
    }
}
