using System.ComponentModel.DataAnnotations.Schema;
using System.Globalization;
using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Строка результата поиска лица.</summary>
public sealed class PersonSearchRow
{
    /// <summary>Идентификатор лица.</summary>
    [Column(PersonSearchRowColumns.КодЛица)]
    public int Id { get; set; }

    /// <summary>Псевдоним лица.</summary>
    [Column(PersonSearchRowColumns.Кличка)]
    public string Name { get; set; } = "";

    /// <summary>ИНН лица.</summary>
    [Column(PersonSearchRowColumns.ИНН)]
    public string? Inn { get; set; }
}

/// <summary>Ограниченная страница результата поиска.</summary>
public sealed record PersonSearchDataResult(IReadOnlyList<PersonSearchRow> Rows, bool HasMore);

/// <summary>Читает страницу поиска лиц через основное подключение DS_person.</summary>
public static class PersonSearchData
{
    /// <summary>Выполняет штатную процедуру один раз и возвращает устойчиво упорядоченную страницу.</summary>
    public static async Task<PersonSearchDataResult> SearchAsync(DbManager db, PersonSearchQuery query,
        int pageSize, CancellationToken cancellationToken = default)
    {
        if (pageSize <= 0) throw new ArgumentOutOfRangeException(nameof(pageSize));
        cancellationToken.ThrowIfCancellationRequested();
        var rows = await db.QueryRequiredStoredProcAsync<PersonSearchRow>(SQLQueries.SP_Лица_Поиск,
            query.ToParameters(checked(pageSize + 1)), cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var ordered = rows.OrderBy(row => row.Name, StringComparer.Create(CultureInfo.CurrentCulture, false))
            .ThenBy(row => row.Id).ToArray();
        return new(ordered.Take(pageSize).ToArray(), ordered.Length > pageSize);
    }
}
