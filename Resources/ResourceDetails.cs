using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Entities.Resources;

/// <summary>Значения основной вкладки, включая различие между пустым НДС и нулём.</summary>
public sealed record ResourceFields(int? Parent, int? Unit, int? Vat, int? Excise);

/// <summary>Строка справочника для выбора в карточке.</summary>
public sealed class ResourceOption
{
    /// <summary>Код значения.</summary>
    public int Id { get; init; }
    /// <summary>Подпись значения.</summary>
    public string Name { get; init; } = "";
    /// <summary>Описание единицы измерения.</summary>
    public string? Description { get; init; }
    /// <summary>Код ОКЕИ без преобразования в число.</summary>
    public string? Okei { get; init; }
    /// <summary>Наименование с пояснением для выбора.</summary>
    public string Caption => string.IsNullOrEmpty(Description) ? Name : $"{Name} — {Description}";
}

/// <summary>Дополнительная единица с коэффициентом к основной.</summary>
public sealed record ResourceExtraUnit
{
    /// <summary>Стабильный код строки, временные коды отрицательны.</summary>
    public int Id { get; init; }
    /// <summary>Справочная единица. Не является ключом строки упаковки.</summary>
    public int UnitId { get; init; }
    /// <summary>Единица измерения.</summary>
    public string Name { get; init; } = "";
    /// <summary>Количество дополнительных единиц.</summary>
    public decimal Amount { get; init; }
    /// <summary>Количество основных единиц.</summary>
    public decimal Equivalent { get; init; }
    /// <summary>Точность дополнительной единицы.</summary>
    public int? Scale { get; init; }
    /// <summary>Исходный коэффициент БД. До перечитывания новой или изменённой строки отсутствует.</summary>
    public double? Coefficient { get; init; }
    /// <summary>Масса брутто.</summary>
    public decimal? Gross { get; init; }
}

/// <summary>Тип с независимыми признаками прямой и родительской связи.</summary>
public sealed class ResourceKind
{
    /// <summary>Код типа.</summary>
    public int Id { get; init; }
    /// <summary>Наименование типа.</summary>
    public string Name { get; init; } = "";
    /// <summary>Идентификатор категории определяет доступные назначения.</summary>
    public int CategoryId { get; init; }
    /// <summary>Категория типа.</summary>
    public string Category { get; init; } = "";
    /// <summary>Есть собственная связь.</summary>
    public bool Direct { get; init; }
    /// <summary>Есть связь у родителя.</summary>
    public bool Inherited { get; init; }
}

/// <summary>Использование ресурса лицом, однозначно заданное кодом связи.</summary>
public sealed record ResourceUsage
{
    /// <summary>Код связи.</summary>
    public int Id { get; init; }
    /// <summary>Код лица.</summary>
    public int PersonId { get; init; }
    /// <summary>Кличка лица.</summary>
    public string Name { get; init; } = "";
    /// <summary>Точность для данного лица.</summary>
    public int? Scale { get; init; }
}

/// <summary>Справочники и независимые операции вкладок ресурса на DS_resource.</summary>
public sealed class ResourceDetails(DbManager db)
{
    private ResourceOption[]? _units, _excise;

    /// <summary>Строит адрес окна экспорта без отправки данных в 1С.</summary>
    public async Task<string?> ExportUrlAsync(int id, string? endpoint, Inventory.Employee actor)
    {
        if (!ResourceAccess.HasAccountingRole(actor) || !Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https") || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment)) return null;
        var kind = (await db.QueryRequiredAsync<int>(SQLQueries.SELECT_ResourceExportKind, new { Id = id })).SingleOrDefault();
        return kind is 4 or 7 ? $"{uri.AbsoluteUri}?_rc=export1sdict&id={id}&dirou=6&dir1s={kind}&resID={id}" : null;
    }

    /// <summary>Основные единицы с кодами ОКЕИ.</summary>
    public async Task<ResourceOption[]> UnitsAsync() => _units ??= (await db.QueryRequiredAsync<ResourceOption>(SQLQueries.SELECT_ResourceUnits)).ToArray();
    /// <summary>Виды подакцизных товаров в порядке формы V3.</summary>
    public async Task<ResourceOption[]> ExciseAsync() => _excise ??= (await db.QueryRequiredAsync<ResourceOption>(SQLQueries.SELECT_ResourceExcise)).ToArray();
    /// <summary>Дополнительные единицы ресурса.</summary>
    public Task<IEnumerable<ResourceExtraUnit>> ExtraAsync(int id) => db.QueryRequiredAsync<ResourceExtraUnit>(SQLQueries.SELECT_ResourceExtraUnits, new { Id = id });
    /// <summary>Типы ресурса и варианты для добавления.</summary>
    public Task<IEnumerable<ResourceKind>> TypesAsync(int id) => db.QueryRequiredAsync<ResourceKind>(SQLQueries.SELECT_ResourceTypes, new { Id = id });
    /// <summary>Связи, созданные документами.</summary>
    public Task<IEnumerable<ResourceUsage>> PeopleAsync(int id) => db.QueryRequiredAsync<ResourceUsage>(SQLQueries.SELECT_ResourcePeople, new { Id = id });

    /// <summary>Назначает или снимает собственный тип независимо от сохранения формы.</summary>
    public async Task<bool> ChangeTypeAsync(ResourceNode row, ResourceKind type, bool add)
    {
        if (!row.Editable || row.Id <= 0 || type.Id <= 0 || (add ? type.Direct || type.Inherited : !type.Direct)) return false;
        return (await db.QueryRequiredAsync<int>(SQLQueries.UPDATE_ResourceType,
            new { Id = row.Id, TypeId = type.Id, Add = add })).SingleOrDefault() == 1;
    }

    /// <summary>Меняет точность одной связи без изменения общей точности.</summary>
    public async Task<bool> ChangeScaleAsync(ResourceNode row, ResourceUsage link, int actor, int scale)
    {
        if (!row.Editable || actor <= 0 || row.Id <= 0 || link.Id <= 0 || scale is < 0 or > 8) return false;
        return (await db.QueryRequiredAsync<int>(SQLQueries.UPDATE_ResourcePersonScale,
            new { Id = row.Id, Actor = actor, Link = link.Id, Person = link.PersonId, Original = link.Scale, Scale = scale })).SingleOrDefault() == 1;
    }
}
