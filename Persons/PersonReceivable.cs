using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Сводка и отдельное право отчёта для доступного лица.</summary>
internal sealed record PersonReceivable(string Description, bool ReportAllowed)
{
    internal static async Task<PersonReceivable?> ReadAsync(DbManager accounting, PersonAccessSnapshot access,
        Employee actor, CancellationToken token)
    {
        if (actor.Id <= 0 || access.PersonId <= 0 || access.Level == PersonAccessLevel.None)
            throw new UnauthorizedAccessException();
        var args = new { access.PersonId, Actor = actor.Id };
        var description = (await accounting.QueryRequiredAsync<string?>(SQLQueries.PersonDebt, args, token)).SingleOrDefault();
        token.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(description)) return null;
        var allowed = (await accounting.QueryRequiredAsync<int>(SQLQueries.PersonDebtReport, args, token)).Single();
        token.ThrowIfCancellationRequested();
        return new(description, allowed == 1);
    }
}
