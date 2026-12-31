using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Stores;

namespace Clayzor.Lib.Entities.Transactions;

/// <summary>Независимый контекст стороны для подбора складов.</summary>
public sealed record TransactionStoreScope
{
    /// <summary>Распорядитель стороны.</summary>
    public int? PersonId { get; init; }
    /// <summary>Хранитель стороны.</summary>
    public int? KeeperId { get; init; }
    /// <summary>Ресурс или валюта для иерархии.</summary>
    public int? ResourceId { get; init; }
    /// <summary>Дата операции.</summary>
    public DateTime Day { get; init; }
}

/// <summary>Фактические владельцы выбранного склада.</summary>
public sealed record TransactionStoreContext
{
    /// <summary>Распорядитель.</summary>
    public int? ManagerId { get; init; }
    /// <summary>Хранитель.</summary>
    public int? KeeperId { get; init; }
}

/// <summary>Чтение зависимых полей сторон без DML.</summary>
public static class TransactionParties
{
    /// <summary>Ищет склады по полному контексту и тому же условию восстановления ID.</summary>
    public static async Task<IReadOnlyList<StoreOption>> StoresAsync(DbManager people, TransactionStoreScope scope,
        string? search, int id, int limitPlusOne, CancellationToken token = default)
    {
        if (scope.PersonId <= 0 || scope.KeeperId <= 0 || scope.ResourceId <= 0 || id < 0 || limitPlusOne is < 1 or > 501)
            throw new FormatException("Некорректный контекст склада.");
        var rows = await people.QueryRequiredAsync<StoreOption>(SQLQueries.SELECT_СкладыФинансовойОперации, new
        {
            scope.PersonId, scope.KeeperId, scope.ResourceId, scope.Day,
            Search = search?.Trim() ?? "", Id = id, LimitPlusOne = limitPlusOne
        }, token);
        token.ThrowIfCancellationRequested();
        return rows.ToArray();
    }

    /// <summary>Возвращает проект доступного лица либо NULL.</summary>
    public static async Task<int?> PersonProjectAsync(DbManager people, int personId, CancellationToken token)
    {
        if (personId <= 0) return null;
        var rows = await people.QueryRequiredAsync<int?>(SQLQueries.SELECT_ПроектЛицаФинансовойОперации,
            new { Id = personId }, token);
        return rows.SingleOrDefault();
    }

    /// <summary>Возвращает точность валюты; отсутствующая запись не превращается в ноль.</summary>
    public static async Task<int> CurrencyScaleAsync(DbManager people, int currencyId, CancellationToken token)
    {
        if (currencyId <= 0) return 2;
        var rows = await people.QueryRequiredAsync<byte?>(SQLQueries.SELECT_ТочностьВалютыФинансовойОперации,
            new { Id = currencyId }, token);
        return rows.SingleOrDefault() is byte scale ? scale : 2;
    }

    /// <summary>Читает фактические стороны выбранного склада.</summary>
    public static async Task<TransactionStoreContext?> StoreContextAsync(DbManager people, int storeId,
        CancellationToken token)
    {
        if (storeId <= 0) return null;
        var rows = await people.QueryRequiredAsync<TransactionStoreContext>(
            SQLQueries.SELECT_КонтекстСкладаФинансовойОперации, new { Id = storeId }, token);
        return rows.SingleOrDefault();
    }
}
