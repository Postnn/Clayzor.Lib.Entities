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

/// <summary>Участники договора и их склады из электронной формы.</summary>
public sealed record ContractPartyStores
{
    /// <summary>Лицо участника 1.</summary>
    public int? Person1 { get; init; }
    /// <summary>Лицо участника 2.</summary>
    public int? Person2 { get; init; }
    /// <summary>Лицо участника 3.</summary>
    public int? Person3 { get; init; }
    /// <summary>Лицо участника 4.</summary>
    public int? Person4 { get; init; }
    /// <summary>Лицо участника 5.</summary>
    public int? Person5 { get; init; }
    /// <summary>Лицо участника 6.</summary>
    public int? Person6 { get; init; }
    /// <summary>Склад участника 1.</summary>
    public int? Store1 { get; init; }
    /// <summary>Склад участника 2.</summary>
    public int? Store2 { get; init; }
    /// <summary>Склад участника 3.</summary>
    public int? Store3 { get; init; }
    /// <summary>Склад участника 4.</summary>
    public int? Store4 { get; init; }
}

/// <summary>Результат поиска лица среди участников договора.</summary>
public sealed record ContractStoreMatch
{
    /// <summary>Лицо найдено среди участников.</summary>
    public bool Matched { get; init; }
    /// <summary>Назначенный склад; NULL требует штатного поиска единственного склада.</summary>
    public int? StoreId { get; init; }
}

/// <summary>Чтение зависимых полей сторон без DML.</summary>
public static class TransactionParties
{
    /// <summary>Ищет склады по полному контексту и тому же условию восстановления ID.</summary>
    public static async Task<IReadOnlyList<StoreOption>> StoresAsync(DbManager people, TransactionStoreScope scope,
        string? search, int id, int limitPlusOne, CancellationToken token = default)
    {
        if (scope.PersonId <= 0 || scope.KeeperId <= 0 || scope.ResourceId < 0 || id < 0 || limitPlusOne is < 1 or > 501)
            throw new FormatException("Некорректный контекст склада.");
        var rows = await people.QueryRequiredAsync<StoreOption>(SQLQueries.SELECT_СкладыФинансовойОперации, new
        {
            scope.PersonId, scope.KeeperId, ResourceId = scope.ResourceId is > 0 ? scope.ResourceId : null, scope.Day,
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

    /// <summary>Читает участников и склады договора на подключении документов.</summary>
    public static async Task<ContractPartyStores?> ContractStoresAsync(DbManager documents, int contractId,
        CancellationToken token = default)
    {
        if (contractId <= 0) return null;
        var rows = await documents.QueryRequiredAsync<ContractPartyStores>(
            SQLQueries.SELECT_СтороныИСкладыДоговораФинансовойОперации, new { Id = contractId }, token);
        return rows.SingleOrDefault();
    }

    /// <summary>Возвращает склад по первому точному индексу участника; для позиций 5/6 склада нет.</summary>
    public static ContractStoreMatch MatchContractStore(ContractPartyStores contract, int? personId)
    {
        var people = new[] { contract.Person1, contract.Person2, contract.Person3,
            contract.Person4, contract.Person5, contract.Person6 };
        if (personId is not > 0) return new();
        var index = Array.FindIndex(people, x => x == personId) + 1;
        if (index == 0) return new();
        var store = index switch
        {
            1 => contract.Store1,
            2 => contract.Store2,
            3 => contract.Store3,
            4 => contract.Store4,
            _ => null
        };
        return new() { Matched = true, StoreId = store };
    }
}
