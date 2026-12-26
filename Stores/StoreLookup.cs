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
    int? Manager = null, int? Resource = null, DateTime? Day = null, int? CardType = null,
    int[]? Types = null, int[]? Managers = null, bool AddVirtual = false, bool NoDependency = false)
{
    /// <summary>Прежняя сигнатура для скомпилированных клиентов. Значения по умолчанию остаются у полного конструктора.</summary>
    public StoreScope(StoreCatalog Catalog, int[] Ids, int[] Selected, int? GroupId,
        int? Manager, int? Resource, DateTime? Day, int? CardType)
        : this(Catalog, Ids, Selected, GroupId, Manager, Resource, Day, CardType, null, null, false, false) { }

    /// <summary>Деконструкция исходных восьми свойств без изменения ограничений объекта.</summary>
    public void Deconstruct(out StoreCatalog Catalog, out int[] Ids, out int[] Selected, out int? GroupId,
        out int? Manager, out int? Resource, out DateTime? Day, out int? CardType)
    {
        (Catalog, Ids, Selected, GroupId, Manager, Resource, Day, CardType) =
            (this.Catalog, this.Ids, this.Selected, this.GroupId, this.Manager, this.Resource, this.Day, this.CardType);
    }
}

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
    internal static int VirtualResource(int? group) =>
        (int)(group is -2 or 2 ? Ресурсы.Товары : Ресурсы.Деньги);

    private sealed record KeeperFilter : PersonSimpleLookupFilter;

    /// <summary>Полный справочник типов склада без ограничения числа совпадений.</summary>
    public const int AllTypes = int.MaxValue;

    /// <summary>Читает ограниченный список. При указании кода заново проверяет доступность строки.</summary>
    public static async Task<StoreOption[]> ReadAsync(DbManager persons, DbManager? documents, Employee actor,
        StoreScope scope, string text, int? id, int limit, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (actor.Id <= 0) throw new UnauthorizedAccessException();
        var ids = scope.Ids.Distinct().ToArray();
        var selected = scope.Selected.ToArray();
        var types = scope.Types?.ToArray();
        var managers = scope.Managers?.ToArray();
        var dependent = scope.Catalog is StoreCatalog.Department or StoreCatalog.Agreement or StoreCatalog.Resource;
        if (types is { Length: 0 or >500 } || managers is { Length: 0 or >500 }
            || types?.Any(x => x != -1 && x <= 0) == true || managers?.Any(x => x <= 0) == true
            || managers != null && scope.Manager != null
            || scope.AddVirtual && managers == null && scope.Manager == null
            || (types != null || managers != null || scope.AddVirtual) && scope.Catalog != StoreCatalog.Store
            || scope.NoDependency && (!dependent || scope.CardType.HasValue)
            || dependent && (ids.Length == 0) != scope.NoDependency)
            throw new FormatException("Не определено ограничение справочника.");
        if ((limit is <1 or >501 && !(scope.Catalog==StoreCatalog.Type && limit==AllTypes)) || scope.Ids.Length > 500 || selected.Length > 500 || ids.Any(x => x <= 0)
            || scope.GroupId is not (null or -2 or -1 or 1 or 2) || scope.Manager <= 0 || scope.Resource <= 0
            || scope.Catalog != StoreCatalog.Store && (scope.Manager != null || scope.Resource != null || scope.Day != null)
            || scope.GroupId != null && scope.Catalog is not (StoreCatalog.Store or StoreCatalog.Type)
            || scope.CardType != null && scope.Catalog != StoreCatalog.Agreement
            || ids.Length != 0 && scope.Catalog is not (StoreCatalog.Department or StoreCatalog.Agreement or StoreCatalog.Resource))
            throw new FormatException("Не определено ограничение справочника.");
        if (id.HasValue && (id == 0 || selected.Contains(id.Value))) return [];
        if (scope.Catalog is StoreCatalog.Bank or StoreCatalog.Keeper)
        {
            static StoreOption Face(PersonLookup person) => new()
            {
                Id = person.Id,
                Name = string.IsNullOrEmpty(person.Name) ? $"#{person.Id}" : person.Name
            };
            var filter = new KeeperFilter { IsBank = scope.Catalog == StoreCatalog.Bank ? true : null, NotIds = selected };
            if (id.HasValue)
            {
                var person = await PersonSimpleLookupData.GetByIdAsync(persons,filter,id,token);
                return person == null ? [] : [Face(person)];
            }
            if (!string.IsNullOrWhiteSpace(text))
            {
                // DSOPerson: 3/4 для банка, 1/0 для хранителя. Не воспроизводим реквизиты локально.
                var bank = scope.Catalog == StoreCatalog.Bank;
                var query = new PersonSearchQuery { Search=text, WhereSearch=bank ? 3 : 1, PersonType=bank ? 4 : 0 };
                var excluded = selected.ToHashSet();
                var matches = await persons.QueryRequiredStoredProcAsync<PersonLookup>(SQLQueries.SP_Лица_Поиск,
                    query.ToParameters(limit + excluded.Count),token);
                token.ThrowIfCancellationRequested();
                return matches.Where(x => !excluded.Contains(x.Id)).Take(limit)
                    .Select(Face).ToArray();
            }
            var people = await PersonSimpleLookupData.SearchAsync(persons,filter,text,false,limit,token);
            return people.Take(limit).Select(Face).ToArray();
        }
        var db = scope.Catalog == StoreCatalog.Agreement
            ? documents ?? throw new InvalidOperationException("Нет подключения к документам.") : persons;
        var search = id != null || text.Length == 0 ? "" : "%" + text.Replace("~","~~").Replace("%","~%").Replace("_","~_").Replace("[","~[") + "%";
        var args = new { Id=id, Ids=ids, Selected=selected, Take=id == null ? limit : 1, Search=search,
            scope.GroupId, scope.Manager, scope.Resource, Day=scope.Day?.Date, scope.AddVirtual, scope.NoDependency,
            VirtualResource=VirtualResource(scope.GroupId), HasManagers=managers != null, Managers=managers ?? [],
            HasTypes=types != null, Types=types ?? [],
            Required=scope.CardType.HasValue ? ids.Length : 1,
            Kinds=new[] { ТипыДокументов.Договор_оказания_услуг, ТипыДокументов.Договор_хранения,
                ТипыДокументов.Договор_транспортировки, ТипыДокументов.Договор_подряда }.Where(x => x != ТипыДокументов.Договор_оказания_услуг || scope.CardType is null or < 11).Select(x => (int)x).ToArray() };
        var rows = await db.QueryRequiredAsync<StoreOption>(SQLQueries.StoreLookupSql(scope.Catalog),args,token);
        token.ThrowIfCancellationRequested();
        return rows.Where(x => (!id.HasValue || x.Id == id) && !selected.Contains(x.Id)).ToArray();
    }
}
