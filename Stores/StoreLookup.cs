using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.Persons;

namespace Clayzor.Lib.Entities.Stores;

/// <summary>Справочник для ограничения Stores.</summary>
public enum StoreCatalog
{
    /// <summary>Склады и счета.</summary>
    Store,
    /// <summary>Типы.</summary>
    Type,
    /// <summary>Ресурсы по корням.</summary>
    Resource,
    /// <summary>Места хранения.</summary>
    Storage,
    /// <summary>Подразделения выбранных компаний.</summary>
    Department,
    /// <summary>Договоры сторон.</summary>
    Agreement,
    /// <summary>Хранители.</summary>
    Keeper,
    /// <summary>Банки.</summary>
    Bank
}

/// <summary>Ids обозначает корни, компании или стороны в зависимости от справочника.</summary>
public sealed record StoreScope(StoreCatalog Catalog, int[] Ids, int[] Selected, int? GroupId = null,
    int? Manager = null, int? Resource = null, DateTime? Day = null, int? CardType = null);

/// <summary>Строка справочника.</summary>
public sealed record StoreOption
{
    /// <summary>Код.</summary>
    public int Id { get; init; }
    /// <summary>Название.</summary>
    public string? Name { get; init; }
    /// <summary>Международный номер.</summary>
    public string? Iban { get; init; }
    /// <summary>Корневой ресурс.</summary>
    public int? Root { get; init; }
    /// <summary>Тип.</summary>
    public string? TypeName { get; init; }
    /// <summary>Ресурс.</summary>
    public string? Resource { get; init; }
    /// <summary>Хранитель.</summary>
    public string? Keeper { get; init; }
    /// <summary>Распорядитель.</summary>
    public string? Manager { get; init; }
    /// <summary>Подпись списка.</summary>
    public string DisplayName => string.Join("/", new[] {Name,Iban}.Where(x => !string.IsNullOrEmpty(x)));
    /// <summary>Разрешение по коду.</summary>
    public string FullName => DisplayName.Length == 0 ? new string('_',21) : DisplayName;
    /// <summary>Обратный порядок в старой подписи.</summary>
    public string GetCaption() => string.Join("/", new[] {Iban,Name}.Where(x => !string.IsNullOrEmpty(x)));
}

/// <summary>Общее ограничение списка и проверки принятого результата.</summary>
public static class StoreLookup
{
    /// <summary>ТипыДокументов.КодТипаДокумента, V4 Enums/Docs.cs.</summary>
    private enum ТипыДокументов
    {
        /// <summary>Договор оказания услуг.</summary>
        Договор_оказания_услуг = 2304,
        /// <summary>Договор хранения.</summary>
        Договор_хранения = 2308,
        /// <summary>Договор транспортировки.</summary>
        Договор_транспортировки = 2310,
        /// <summary>Договор подряда.</summary>
        Договор_подряда = 2311
    }

    private sealed record KeeperFilter : PersonSimpleLookupFilter;

    /// <summary>Читает ограниченный список. При указании кода заново проверяет доступность строки.</summary>
    public static async Task<StoreOption[]> ReadAsync(DbManager persons, DbManager? documents, Employee actor,
        StoreScope scope, string text, int? id, int limit, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (actor.Id <= 0) throw new UnauthorizedAccessException();
        var ids = scope.Ids.Distinct().ToArray();
        var selected = scope.Selected.ToArray();
        if (limit is <1 or >500 || scope.Ids.Length > 500 || selected.Length > 500 || ids.Any(x => x <= 0)
            || scope.GroupId is not (null or -2 or -1 or 1 or 2) || scope.Manager <= 0 || scope.Resource <= 0
            || scope.Catalog is StoreCatalog.Department or StoreCatalog.Agreement or StoreCatalog.Resource && ids.Length == 0
            || scope.Catalog != StoreCatalog.Store && (scope.Manager != null || scope.Resource != null || scope.Day != null)
            || scope.GroupId != null && scope.Catalog is not (StoreCatalog.Store or StoreCatalog.Type)
            || scope.CardType != null && scope.Catalog != StoreCatalog.Agreement
            || ids.Length != 0 && scope.Catalog is not (StoreCatalog.Department or StoreCatalog.Agreement or StoreCatalog.Resource))
            throw new FormatException("Не определено ограничение справочника.");
        if (id.HasValue && (id == 0 || selected.Contains(id.Value))) return [];
        if (scope.Catalog is StoreCatalog.Bank or StoreCatalog.Keeper)
        {
            var filter = new KeeperFilter { IsBank = scope.Catalog == StoreCatalog.Bank ? true : null, NotIds = selected };
            if (id.HasValue)
            {
                var person = await PersonSimpleLookupData.GetByIdAsync(persons,filter,id,token);
                return person == null ? [] : [new() { Id = person.Id, Name = person.Name }];
            }
            var people = await PersonSimpleLookupData.SearchAsync(persons,filter,text,false,limit,token);
            return people.Take(limit).Select(x => new StoreOption { Id=x.Id,Name=x.Name }).ToArray();
        }
        var db = scope.Catalog == StoreCatalog.Agreement
            ? documents ?? throw new InvalidOperationException("Нет подключения к документам.") : persons;
        var search = id != null || text.Length == 0 ? "" : "%" + text.Replace("~","~~").Replace("%","~%").Replace("_","~_").Replace("[","~[") + "%";
        var args = new { Id=id, Ids=ids, Selected=selected, Take=id == null ? limit : 1, Search=search,
            scope.GroupId, scope.Manager, scope.Resource, Day=scope.Day?.Date,
            Required=scope.CardType.HasValue ? ids.Length : 1,
            Kinds=Enum.GetValues<ТипыДокументов>().Where(x => x != ТипыДокументов.Договор_оказания_услуг || scope.CardType is null or < 11).Select(x => (int)x).ToArray() };
        var rows = await db.QueryRequiredAsync<StoreOption>(SQLQueries.StoreLookupSql(scope.Catalog),args,token);
        token.ThrowIfCancellationRequested();
        return rows.Where(x => (!id.HasValue || x.Id == id) && !selected.Contains(x.Id)).ToArray();
    }
}
