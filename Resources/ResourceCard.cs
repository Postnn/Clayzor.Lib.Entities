using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;

namespace Clayzor.Lib.Entities.Resources;

/// <summary>Действие, выбранное в меню ресурса.</summary>
public enum ResourceAction
{
    /// <summary>Открытие существующей записи.</summary>
    Open,
    /// <summary>Создание дочерней записи.</summary>
    Child,
    /// <summary>Копирование в ту же группу.</summary>
    Copy,
    /// <summary>Удаление с явным подтверждением.</summary>
    Delete,
    /// <summary>Создание из внешнего селектора без заранее выбранного родителя.</summary>
    New
}

public sealed partial class ResourceNode
{
    /// <summary>Право изменения по представлению текущего сотрудника.</summary>
    public bool Editable { get; init; }
    /// <summary>Код основной единицы измерения.</summary>
    public int? UnitId { get; init; }
    /// <summary>Общая точность.</summary>
    public int? Scale { get; init; }
    /// <summary>Особый режим НДС.</summary>
    public int? SpecialVat { get; init; }
    /// <summary>Код подакцизного товара.</summary>
    public int? ExciseId { get; init; }
    /// <summary>Последний редактор.</summary>
    public int? ChangedBy { get; init; }

    /// <summary>Начальные значения для редактирования, наследования и копирования.</summary>
    public ResourceFields Fields(ResourceAction action) => action == ResourceAction.Child
        ? new(Id, UnitId, null, null) : new(Parent, UnitId, SpecialVat, ExciseId);

    /// <summary>Версия карточки по времени изменения в БД.</summary>
    public DateTime? ChangedAt { get; init; }

    /// <summary>Читает актуальную карточку без изменения состояния дерева.</summary>
    public static async Task<ResourceNode?> ReadCardAsync(DbManager db, int id, ResourceScope? scope = null)
    {
        if (id <= 0) return null;
        var row = (await db.QueryRequiredAsync<ResourceNode>(SQLQueries.SELECT_ResourceCard,
            new { Id = id, Roots = scope?.RootXml ?? "", RootCount = scope?.Roots.Count ?? 0, People = "" })).SingleOrDefault();
        return row?.Id == id ? row : null;
    }

    /// <summary>Выбор допустимого родителя, без самого узла и его потомков.</summary>
    public static async Task<ResourceLookup[]> ParentsAsync(DbManager db, ResourceScope scope, int? exclude,
        string search, int? id, int limit, CancellationToken token)
    {
        var rows = await db.QueryRequiredAsync<ResourceLookup>(SQLQueries.SELECT_ResourceParents, new
        {
            Roots = scope.RootXml, RootCount = scope.Roots.Count, People = "", Search = search,
            Id = id, Limit = limit, Exclude = exclude
        }, token);
        return rows.Where(x => x.Id > 0).ToArray();
    }

    /// <summary>Унаследованное разрешение меню V3 на DS_person.</summary>
    public static async Task<bool> MenuAsync(DbManager persons, int id, int actor) =>
        actor > 0 && id > 0 && (await persons.QueryRequiredAsync<int>(SQLQueries.SELECT_ResourceMenuAccess,
            new { Id = id, Actor = actor })).Any(x => x == 1);

    /// <summary>Возвращает копию загруженного узла с обновлёнными полями карточки.</summary>
    public ResourceNode WithCard(ResourceNode card)
    {
        if (card.Id != Id) throw new ArgumentException("Код ресурса изменился.");
        return new ResourceNode
        {
            Id = Id, Parent = card.Parent, ChangedBy = card.ChangedBy, Left = Left, Right = Right, HasChildren = HasChildren,
            TextMatch = TextMatch, Total = Total, Currency = card.Currency, TotalLinks = TotalLinks, MatchingLinks = MatchingLinks,
            Name = card.Name, LatinName = card.LatinName, Editable = card.Editable, ChangedAt = card.ChangedAt,
            Scale = card.Scale, UnitId = card.UnitId, SpecialVat = card.SpecialVat, ExciseId = card.ExciseId
        };
    }

    /// <summary>Проверка полей перед поиском совпадений и повторно перед записью.</summary>
    public static (string Name, string Latin, int Scale) ValidateCard(string name, string latin, string precision)
    {
        name = Normalize(name);
        latin = Normalize(latin);
        if (name.Length == 0) throw new FormatException("Укажите наименование");
        if (latin.Any(c => c is >= '\u0400' and <= '\u04ff'))
            throw new FormatException("Запрещено использовать символы кириллицы в международном наименовании");
        if (string.IsNullOrWhiteSpace(precision)) throw new FormatException("Укажите точность");
        if (!int.TryParse(precision, out var scale) || scale is < 0 or > 8)
            throw new FormatException("Точность должна находиться в диапазоне от 0 до 8");
        if (name.Length > 250 || latin.Length > 250) throw new FormatException("Наименование не должно превышать 250 символов.");
        return (name, latin, scale);
    }

    /// <summary>Сохраняет основные поля, копирует дополнительные единицы только при явном копировании.</summary>
    public async Task<ResourceNode> SaveCardAsync(DbManager db, DbManager persons, int actor, ResourceAction action,
        string name, string latin, string precision, ResourceFields? fields = null, string? rights = null, ResourceUnitChanges? units = null, string? scales = null, ResourceScope? scope = null)
    {
        int scale;
        (name, latin, scale) = ValidateCard(name, latin, precision);
        if (action == ResourceAction.New)
        {
            if (Id != 0 || fields?.Parent is not > 0 || rights != null || scales != null || units?.Original.Length > 0)
                throw new FormatException("Укажите родительский ресурс.");
            var parent = await ReadCardAsync(db, fields.Parent.Value, scope)
                ?? throw new FormatException("Родительский ресурс недоступен.");
            return await parent.SaveCardAsync(db, persons, actor, ResourceAction.Child, name, latin, precision, fields,
                units: units, scope: scope);
        }
        var child = action == ResourceAction.Child;
        var copy = action == ResourceAction.Copy;
        if ((!child && !copy && action != ResourceAction.Open) || (copy && Parent is not > 0) ||
            !Editable || !await MenuAsync(persons, Id, actor))
            throw new FormatException("Недостаточно прав для сохранения ресурса.");
        var initial = Fields(action);
        fields ??= initial;
        var move = fields.Parent != initial.Parent;
        var unitChanges = units?.ToXml(initial.Unit, fields.Unit);
        if ((initial.Parent.HasValue && fields.Parent is not > 0) || (move && initial.Parent == null) ||
            (!child && !copy && fields.Parent == Id))
            throw new FormatException("Укажите допустимый родительский ресурс.");
        if (fields.Vat is not (null or 0 or 1)) throw new FormatException("Недопустимый режим НДС.");
        if (!child && !copy && name == Name && latin == LatinName && scale == Scale && fields == initial && unitChanges == null)
        {
            if (rights != null || scales != null) await SaveLinksAsync(db, actor, rights, scales);
            return this;
        }
        var result = (await db.QueryRequiredAsync<ResourceNode>(SQLQueries.SAVE_ResourceCard, new
        {
            Actor = actor, Source = Id, Stamp = ChangedAt, OriginalParent = Parent, OriginalName = Name,
            Roots = scope?.RootXml ?? "", RootCount = scope?.Roots.Count ?? 0,
            Create = child || copy, Copy = copy, fields.Parent, Name = name, Latin = latin,
            fields.Unit, Scale = scale, fields.Vat, fields.Excise, Move = move, ChangeUnit = !child && fields.Unit != UnitId, Rights = rights, Scales = scales, UnitChanges = unitChanges
        })).SingleOrDefault();
        if (result == null || result.Id <= 0 || (child || copy ? result.Id == Id : result.Id != Id))
            throw new FormatException("Не удалось подтвердить сохранение. Обновите карточку и проверьте права.");
        return result;
    }

    /// <summary>Применяет только изменения связей или прямых прав отдельного редактора.</summary>
    public async Task SaveLinksAsync(DbManager db, int actor, string? rights, string? scales)
    {
        if (rights == null && scales == null) return;
        if (!Editable || Id <= 0 || actor <= 0 ||
            (await db.QueryRequiredAsync<int>(SQLQueries.SAVE_ResourceLinks,
                new { Source = Id, Actor = actor, Rights = rights, Scales = scales })).SingleOrDefault() != 1)
            throw new FormatException("Состав связей или права изменились. Обновите данные и повторите изменение.");
    }

    private static string Normalize(string value) => (value ?? "").Replace("\r\n", " ").Replace("\r", " ").Replace("\n", " ").Trim();

    /// <summary>Проверяет цель и замену, выполняет штатную процедуру и проверяет результат.</summary>
    public async Task<bool> DeleteCardAsync(DbManager db, DbManager persons, DbManager users, int actor, int replacement, ResourceScope? scope = null)
    {
        if (Id <= 0 || Parent is not > 0 || replacement == Id || (replacement != -1 && replacement <= 0) ||
            !await MenuAsync(persons, Id, actor)) return false;
        var source = await ReadCardAsync(db, Id, scope);
        if (source is not { Editable: true } || source.Parent != Parent || source.ChangedAt != ChangedAt) return false;
        if (replacement > 0)
        {
            var target = await ReadCardAsync(db, replacement, scope);
            if (target == null || target.UnitId != source.UnitId) return false;
        }
        var codes = (await users.QueryRequiredAsync<int>(SQLQueries.DELETE_ResourceCard, new { Id, Replacement = replacement })).ToArray();
        return codes is [0] && await ReadCardAsync(db, Id) == null &&
            (replacement == -1 || await ReadCardAsync(db, replacement, scope) is { } remaining && remaining.UnitId == source.UnitId);
    }
}
