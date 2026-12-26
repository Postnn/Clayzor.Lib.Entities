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
}
