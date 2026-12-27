using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Читает права на лицо через подтверждённую функцию Справочников.</summary>
public static class PersonAccessData
{
    /// <summary>Читает уровень и фактическую проверенность лица без закрытых разделов.</summary>
    public static async Task<PersonAccessSnapshot?> ReadSnapshotAsync(
        DbManager db, int personId, CancellationToken cancellationToken = default) =>
        (await ReadDossierAccessAsync(db, personId, cancellationToken)).Access;

    internal static async Task<(PersonAccessSnapshot? Access, bool BusinessProject)> ReadDossierAccessAsync(
        DbManager db, int personId, CancellationToken cancellationToken)
    {
        var row = (await db.QueryRequiredAsync<PersonAccessRow>(SQLQueries.SELECT_PersonAccessSnapshot,
            new { PersonId = personId, CardId = 0 }, cancellationToken)).SingleOrDefault();
        if (row is null) return (null, false);
        if (row.AccessLevel is < 0 or > 4)
            throw new InvalidOperationException($"Неизвестный уровень доступа к лицу: {row.AccessLevel}.");
        return (new(row.PersonId, (PersonAccessLevel)row.AccessLevel, row.Verified, row.PersonType),
            row.AccessLevel > 0 && row.BusinessProjectId.HasValue);
    }

    private sealed class PersonAccessRow
    {
        public int PersonId { get; set; }
        public int AccessLevel { get; set; }
        public bool Verified { get; set; }
        public int PersonType { get; set; }
        /// <summary>Бизнес-проект для печати реквизитов.</summary>
        public int? BusinessProjectId { get; set; }
    }

    /// <summary>Возвращает актуальный уровень доступа к лицу через DS_person.</summary>
    public static async Task<PersonAccessLevel> GetAccessLevelAsync(
        DbManager db, int personId, CancellationToken cancellationToken = default)
    {
        var value = (await db.QueryRequiredAsync<int>(SQLQueries.SELECT_PersonAccessLevel,
            new { PersonId = personId }, cancellationToken)).Single();
        if (value is < 0 or > 4)
            throw new InvalidOperationException($"Неизвестный уровень доступа к лицу: {value}.");
        return (PersonAccessLevel)value;
    }
}
