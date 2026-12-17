using System.ComponentModel.DataAnnotations.Schema;
using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Формат регистрационных номеров лица по территории.</summary>
public sealed class PersonRegistrationFormat
{
    /// <summary>Код территории.</summary>
    [Column("КодТерритории")]
    public int TerritoryId { get; set; }

    /// <summary>Название ОГРН.</summary>
    [Column("НазваниеОГРН")]
    public string OgrnName { get; set; } = "";

    /// <summary>Название ИНН.</summary>
    [Column("НазваниеИНН")]
    public string InnName { get; set; } = "";

    /// <summary>Второе название ИНН.</summary>
    [Column("НазваниеИНН2")]
    public string InnName2 { get; set; } = "";

    /// <summary>Название ОКПО.</summary>
    [Column("НазваниеОКПО")]
    public string OkpoName { get; set; } = "";

    /// <summary>Формат ОГРН.</summary>
    [Column("ФорматОГРН")]
    public string OgrnFormat { get; set; } = "";

    /// <summary>Длина первой части ИНН.</summary>
    [Column("ДлинаИНН1")]
    public int InnLength1 { get; set; }

    /// <summary>Длина второй части ИНН.</summary>
    [Column("ДлинаИНН2")]
    public int InnLength2 { get; set; }

    /// <summary>Длина первой части ОКПО.</summary>
    [Column("ДлинаОКПО1")]
    public int OkpoLength1 { get; set; }

    /// <summary>Длина второй части ОКПО.</summary>
    [Column("ДлинаОКПО2")]
    public int OkpoLength2 { get; set; }
}

/// <summary>Читает форматы регистрационных номеров через DS_person.</summary>
public static class PersonRegistrationFormatData
{
    /// <summary>Возвращает формат территории либо null при его отсутствии.</summary>
    public static async Task<PersonRegistrationFormat?> GetByTerritoryAsync(DbManager db, int territoryId,
        CancellationToken cancellationToken = default)
    {
        if (territoryId <= 0) return null;
        return (await db.QueryRequiredAsync<PersonRegistrationFormat>(SQLQueries.SELECT_PersonRegistrationFormat,
            new { TerritoryId = territoryId }, cancellationToken)).SingleOrDefault();
    }
}
