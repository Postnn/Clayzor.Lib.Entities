using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Читает права на лицо через подтверждённую функцию Справочников.</summary>
public static class PersonAccessData
{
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
