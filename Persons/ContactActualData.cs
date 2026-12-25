using System.Data;
using Clayzor.Lib.DALC;
using Dapper;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Последняя подтверждённая актуальность контактов лица.</summary>
public sealed class ContactActualSnapshot
{
    /// <summary>Код лица.</summary>
    public int PersonId { get; set; }
    /// <summary>Код автора.</summary>
    public int? ChangedBy { get; set; }
    /// <summary>UTC-дата подтверждения.</summary>
    public DateTime? ChangedAt { get; set; }
    /// <summary>Имя автора.</summary>
    public string? ChangedByName { get; set; }
}

/// <summary>Читает и подтверждает актуальность контактов с фактическим автором.</summary>
public static class ContactActualData
{
    /// <summary>Возвращает последнюю запись только при доступе к лицу.</summary>
    public static async Task<ContactActualSnapshot?> ReadAsync(DbManager db, int personId,
        CancellationToken cancellationToken = default)
    {
        if (personId <= 0) return null;
        var access = await PersonAccessData.ReadSnapshotAsync(db, personId, cancellationToken);
        if (access is null || access.Level == PersonAccessLevel.None) return null;
        var rows = await db.QueryRequiredAsync<ContactActualSnapshot>(SQLQueries.SELECT_ContactActual,
            new { PersonId = personId }, cancellationToken);
        return rows.FirstOrDefault();
    }

    /// <summary>Добавляет одну запись после свежего положительного доступа; ошибка не является успехом.</summary>
    public static async Task<bool> ConfirmAsync(DbManager db, int personId, int currentEmployeeId,
        CancellationToken cancellationToken = default)
    {
        if (personId <= 0 || currentEmployeeId <= 0) return false;
        var args = new { PersonId = personId, CurrentEmployeeId = currentEmployeeId };
        return await db.RunDbAsync(SQLQueries.INSERT_ContactActual, args, async connection =>
        {
            using var transaction = connection.BeginTransaction();
            try
            {
                var access = (await connection.QueryAsync<AccessRow>(new CommandDefinition(
                    SQLQueries.SELECT_PersonAccessSnapshot, new { PersonId = personId, CardId = 0 }, transaction,
                    cancellationToken: cancellationToken))).SingleOrDefault();
                if (access is null || access.AccessLevel <= 0)
                {
                    transaction.Rollback();
                    return false;
                }
                var inserted = await connection.ExecuteAsync(new CommandDefinition(SQLQueries.INSERT_ContactActual,
                    args, transaction, cancellationToken: cancellationToken));
                if (inserted != 1)
                {
                    transaction.Rollback();
                    return false;
                }
                transaction.Commit();
                return true;
            }
            catch
            {
                transaction.Rollback();
                throw;
            }
        });
    }

    private sealed class AccessRow
    {
        public int AccessLevel { get; set; }
    }
}
