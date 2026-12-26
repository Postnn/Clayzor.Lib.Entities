using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Чтение значений для старого клиента Persons без кэширования контекста.</summary>
internal static class PersonSoapData
{
    private static async Task<string?> SingleAsync(DbManager db, Employee actor, string sql,
        object args, CancellationToken token, bool scalar = false)
    {
        if (actor.Id <= 0) throw new UnauthorizedAccessException();
        var values = (await db.QueryRequiredAsync<string?>(sql, args, token)).ToArray();
        if (scalar) return values.SingleOrDefault();
        return values.Length == 1 ? values[0] : null;
    }

    internal static async Task<string> CaptionAsync(DbManager persons, Employee actor, int id, CancellationToken token)
    {
        var caption = await SingleAsync(persons, actor, SQLQueries.PersonSoapCaption,
            new { Actor = actor.Id, Id = id }, token, scalar: true);
        return string.IsNullOrEmpty(caption) ? $"#{id}" : caption;
    }

    internal static async Task<string> DocumentPersonAsync(DbManager documents, Employee actor, CancellationToken token) =>
        await SingleAsync(documents, actor, SQLQueries.PersonSoapDocument, new { Actor = actor.Id }, token) ?? "";

    internal static async Task<string> FullNameAsync(DbManager persons, Employee actor, int id, DateTime day, CancellationToken token)
    {
        var name = await SingleAsync(persons, actor, SQLQueries.PersonSoapFullName,
            new { Actor = actor.Id, Id = id, Day = day }, token);
        return string.IsNullOrEmpty(name) ? $"#{id}" : name;
    }

    internal static async Task<int> TypeAsync(DbManager persons, Employee actor, int id, CancellationToken token)
    {
        if (actor.Id <= 0) throw new UnauthorizedAccessException();
        return (await persons.QueryRequiredAsync<int>(SQLQueries.PersonSoapType,
            new { Actor = actor.Id, Id = id }, token)).SingleOrDefault(-1);
    }

    internal static async Task<string> InnAsync(DbManager persons, Employee actor, int id, CancellationToken token)
    {
        var inn = await SingleAsync(persons, actor, SQLQueries.PersonSoapInn,
            new { Actor = actor.Id, Id = id }, token, scalar: true);
        return inn is null or "-1" ? $"#{id}" : inn;
    }

    internal sealed class Info
    {
        /// <summary>Краткое название.</summary>
        public string FullName { get; set; } = "";
        /// <summary>ИНН в исходном формате.</summary>
        public string Inn { get; set; } = "";
        /// <summary>Корреспондентский счёт.</summary>
        public string CorAccount { get; set; } = "";
        /// <summary>Идентификационный код банка.</summary>
        public string Bik { get; set; } = "";
        /// <summary>Бизнес-проект.</summary>
        public string BProject { get; set; } = "";
        /// <summary>Код постановки на учёт.</summary>
        public string Kpp { get; set; } = "";
        /// <summary>Юридический адрес.</summary>
        public string JAddress { get; set; } = "";
    }

    internal static async Task<Info> InfoAsync(DbManager persons, Employee actor, int id, DateTime day, CancellationToken token)
    {
        if (actor.Id <= 0) throw new UnauthorizedAccessException();
        var rows = (await persons.QueryRequiredAsync<Info>(SQLQueries.PersonSoapInfo,
            new { Actor = actor.Id, Id = id, Day = day }, token)).ToArray();
        return rows.Length == 1 ? rows[0] : new Info { FullName = $"#{id}" };
    }

    private sealed class ContactRow
    {
        /// <summary>Тип контакта.</summary>
        public int Kind { get; set; }
        /// <summary>Значение контакта или подпись типа.</summary>
        public string Value { get; set; } = "";
    }

    internal static async Task<(string Phones, string Address)> ContactsAsync(DbManager persons, Employee actor,
        int id, CancellationToken token)
    {
        if (actor.Id <= 0) throw new UnauthorizedAccessException();
        var rows = (await persons.QueryRequiredAsync<ContactRow>(SQLQueries.PersonSoapContacts,
            new { Actor = actor.Id, Id = id }, token)).ToArray();
        var phones = string.Join(", ", rows.Where(x => x.Kind == 20).Select(x => x.Value)).Trim();
        return (phones, rows.FirstOrDefault(x => x.Kind == 13 && !string.IsNullOrEmpty(x.Value))?.Value ?? "");
    }

    internal static async Task<string> ContactTypesAsync(DbManager persons, Employee actor, CancellationToken token)
    {
        if (actor.Id <= 0) throw new UnauthorizedAccessException();
        var types = await persons.QueryRequiredAsync<ContactRow>(SQLQueries.PersonSoapContactTypes,
            new { Actor = actor.Id }, token);
        return string.Join(";", types.Select(x => $"{x.Kind};{x.Value}"));
    }

    internal static async Task<string> RailCaptionAsync(DbManager persons, Employee actor, int id,
        bool formatted, CancellationToken token)
    {
        var text = await SingleAsync(persons, actor, SQLQueries.PersonSoapRailCaption,
            new { Actor = actor.Id, Id = id, Formatted = formatted }, token, scalar: true);
        return string.IsNullOrEmpty(text) ? $"#{id}" : text;
    }

    internal static async Task<int> UnionCountAsync(DbManager persons, Employee actor, int id, CancellationToken token)
    {
        if (actor.Id <= 0) throw new UnauthorizedAccessException();
        return (await persons.QueryRequiredAsync<int>(SQLQueries.PersonSoapUnion, new { Actor = actor.Id, Id = id }, token)).Single();
    }

    internal static async Task<string> AddressAsync(DbManager persons, Employee actor, string zip, string region,
        string city, string address, int country, CancellationToken token) =>
        await SingleAsync(persons, actor, SQLQueries.PersonSoapAddress, new
        {
            Actor = actor.Id, АдресИндекс = zip, АдресОбласть = region, АдресГород = city, Адрес = address, КодСтраны = country
        }, token, scalar: true) ?? "";
}
