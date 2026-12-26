using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Связь для выбора с неизменным ID и подписями обеих сторон.</summary>
public sealed record PersonLinkLookup
{
    /// <summary>Код связи.</summary>
    public int Id { get; init; }
    /// <summary>Видимая подпись в направлении фильтра.</summary>
    public string Name { get; init; } = "";
    /// <summary>Код типа связи.</summary>
    public int TypeId { get; init; }
    /// <summary>Код родителя.</summary>
    public int ParentId { get; init; }
    /// <summary>Код потомка.</summary>
    public int ChildId { get; init; }
    /// <summary>Подпись родителя.</summary>
    public string ParentName { get; init; } = "";
    /// <summary>Подпись потомка.</summary>
    public string ChildName { get; init; } = "";
}

/// <summary>Контакт для выбора с владельцем, типом и необязательной связью.</summary>
public sealed record PersonContactLookup
{
    /// <summary>Код контакта.</summary>
    public int Id { get; init; }
    /// <summary>Текст контакта.</summary>
    public string Name { get; init; } = "";
    /// <summary>Код владельца.</summary>
    public int PersonId { get; init; }
    /// <summary>Код типа контакта.</summary>
    public int TypeId { get; init; }
    /// <summary>Код связи, если контакт относится к ней.</summary>
    public int? LinkId { get; init; }
}

/// <summary>Читает отдельные наборы выбора связей и контактов без записи.</summary>
public static class PersonLookupSelectionData
{
    /// <summary>Ищет связи с фильтрами сторон и типов; StartFrom начинается с 1, LimitPlusOne включает маркер продолжения.</summary>
    public static async Task<IReadOnlyList<PersonLinkLookup>> SearchLinksAsync(DbManager db, string? search,
        bool startsWith, int? parentId, int? childId, IReadOnlyList<int> typeIds, int startFrom, int limitPlusOne,
        int id = 0, CancellationToken cancellationToken = default)
    {
        return (await db.QueryRequiredAsync<PersonLinkLookup>(SQLQueries.SELECT_PersonLinkLookup, new
        {
            Id = id, ParentId = parentId ?? 0, ChildId = childId ?? 0,
            TypeIdsXml = IdsXml(typeIds), Search = string.IsNullOrWhiteSpace(search) ? "" : search.Trim(), StartsWith = startsWith,
            StartFrom = Math.Max(1, startFrom), LimitPlusOne = Math.Max(1, limitPlusOne)
        }, cancellationToken)).ToArray();
    }

    /// <summary>Ищет контакты владельца через legacy-процедуру и применяет типы к восстановлению и поиску.</summary>
    public static async Task<IReadOnlyList<PersonContactLookup>> SearchContactsAsync(DbManager db, int personId,
        string? search, IReadOnlyList<int> typeIds, CancellationToken cancellationToken = default)
    {
        if (personId <= 0) return [];
        var rows = await db.QueryRequiredStoredProcAsync<ContactRow>(SQLQueries.SP_PersonContactLookup, new
        {
            кодЛица = personId, строкаПоиска = search ?? "",
            СписокКодовТиповКонтактов = string.Join(',', typeIds.Distinct())
        }, cancellationToken: cancellationToken);
        return rows.Select(row => new PersonContactLookup
        {
            Id = row.КодКонтакта, Name = row.Контакт ?? "",
            PersonId = row.КодЛица == 0 ? personId : row.КодЛица,
            TypeId = row.КодТипаКонтакта, LinkId = row.КодСвязиЛиц
        }).ToArray();
    }

    /// <summary>Возвращает контакт только при совпадении владельца, типа и доступа.</summary>
    public static Task<PersonContactLookup?> GetContactByIdAsync(DbManager db, int personId,
        IReadOnlyList<int> typeIds, int id, CancellationToken cancellationToken = default) =>
        GetContactByIdAsync(db, personId, typeIds, id, 0, cancellationToken);

    /// <summary>Возвращает контакт с учётом предпочтительного типа владельца, контекста стороны и доступа.</summary>
    public static async Task<PersonContactLookup?> GetContactByIdAsync(DbManager db, int personId,
        IReadOnlyList<int> typeIds, int id, int ownerType, CancellationToken cancellationToken = default)
    {
        if (personId <= 0 || id <= 0) return null;
        var result = (await db.QueryRequiredAsync<PersonContactLookup>(SQLQueries.SELECT_PersonContactLookupById,
            new { Id = id, PersonId = personId, TypeIdsXml = IdsXml(typeIds), OwnerType = ownerType },
            cancellationToken)).SingleOrDefault();
        if (result is null || result.PersonId == personId) return result;
        return result is { PersonId: 0, LinkId: > 0 } ? result with { PersonId = personId } : null;
    }

    /// <summary>Формирует безопасный XML-набор числовых ID для SQL Server 2008 R2.</summary>
    internal static string IdsXml(IEnumerable<int> ids) => "<r>" +
        string.Concat(ids.Distinct().Where(id => id > 0).Select(id => $"<p id=\"{id}\"/>")) + "</r>";

    private sealed class ContactRow
    {
        public int КодКонтакта { get; set; }
        public int КодЛица { get; set; }
        public int КодТипаКонтакта { get; set; }
        public int? КодСвязиЛиц { get; set; }
        public string? Контакт { get; set; }
    }
}
