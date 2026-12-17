using System.ComponentModel.DataAnnotations.Schema;
using Clayzor.Lib.DALC;
using Dapper;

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

/// <summary>Колонка сортировки результата поиска.</summary>
public enum PersonSearchSortField
{
    /// <summary>Псевдоним.</summary>
    Nickname,
    /// <summary>ИНН.</summary>
    Inn
}

/// <summary>Параметры одной страницы результата поиска.</summary>
public sealed record PersonSearchPageRequest(int PageNumber, int PageSize,
    PersonSearchSortField SortField, bool Descending);

/// <summary>Страница и общее число строк результата поиска.</summary>
public sealed record PersonSearchDataResult(IReadOnlyList<PersonSearchRow> Rows, int TotalCount);

/// <summary>Читает страницы поиска лиц через основное подключение DS_person.</summary>
public static class PersonSearchData
{
    /// <summary>Возвращает запрошенную страницу и общее число строк без ограничения PersonSelectTop.</summary>
    public static async Task<PersonSearchDataResult> SearchAsync(DbManager db, PersonSearchQuery query,
        PersonSearchPageRequest request, CancellationToken cancellationToken = default)
    {
        if (request.PageNumber <= 0) throw new ArgumentOutOfRangeException(nameof(request.PageNumber));
        if (request.PageSize <= 0) throw new ArgumentOutOfRangeException(nameof(request.PageSize));
        cancellationToken.ThrowIfCancellationRequested();
        var direction = request.Descending ? "DESC" : "ASC";
        var orderBy = request.SortField switch
        {
            PersonSearchSortField.Nickname => $"Кличка {direction}, КодЛица ASC",
            PersonSearchSortField.Inn => $"ИНН {direction}, КодЛица ASC",
            _ => throw new ArgumentOutOfRangeException(nameof(request.SortField))
        };
        var parameters = query.ToParameters();
        parameters.Add("__start", checked((request.PageNumber - 1) * request.PageSize + 1));
        parameters.Add("__end", checked(request.PageNumber * request.PageSize));
        var sql = string.Format(SQLQueries.EXEC_PersonSearchPage, orderBy);
        return await db.RunDbAsync(async connection =>
        {
            using var result = await connection.QueryMultipleAsync(new CommandDefinition(
                sql, parameters, cancellationToken: cancellationToken));
            var total = await result.ReadSingleAsync<int>();
            var rows = (await result.ReadAsync<PersonSearchRow>()).AsList();
            return new PersonSearchDataResult(rows, total);
        });
    }
}
