using System.ComponentModel.DataAnnotations.Schema;
using Clayzor.Lib.DALC;
using Dapper;
using Microsoft.Data.SqlClient;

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
    PersonSearchSortField SortField, bool Descending,
    PersonSearchSortField? SecondarySortField = null, bool SecondaryDescending = false);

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
        string Order(PersonSearchSortField field, bool descending) => field switch
        {
            PersonSearchSortField.Nickname => $"Кличка {(descending ? "DESC" : "ASC")}",
            PersonSearchSortField.Inn => $"ИНН {(descending ? "DESC" : "ASC")}",
            _ => throw new ArgumentOutOfRangeException(nameof(request.SortField))
        };
        var orderBy = Order(request.SortField, request.Descending);
        if (request.SecondarySortField is { } secondary && secondary != request.SortField)
            orderBy += ", " + Order(secondary, request.SecondaryDescending);
        orderBy += ", КодЛица ASC";
        var parameters = query.ToParameters();
        parameters.Add("__start", checked((request.PageNumber - 1) * request.PageSize + 1));
        parameters.Add("__end", checked(request.PageNumber * request.PageSize));
        var sql = string.Format(SQLQueries.EXEC_PersonSearchPage, orderBy);
        return await db.RunDbAsync(sql, parameters, async connection =>
        {
            try
            {
                using var result = await connection.QueryMultipleAsync(new CommandDefinition(
                    sql, parameters, cancellationToken: cancellationToken));
                var total = await result.ReadSingleAsync<int>();
                var rows = (await result.ReadAsync<PersonSearchRow>()).AsList();
                return new PersonSearchDataResult(rows, total);
            }
            catch (SqlException) when (cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(cancellationToken);
            }
        });
    }

    /// <summary>Проверяет ID одним свежим выполнением той же процедуры и исходного фильтра.</summary>
    public static async Task<bool> CanSelectAsync(DbManager db, PersonSearchQuery query, int id,
        CancellationToken cancellationToken = default)
    {
        if (id <= 0) return false;
        cancellationToken.ThrowIfCancellationRequested();
        var parameters = query.ToParameters();
        parameters.Add("PersonId", id);
        return await db.RunDbAsync(SQLQueries.EXEC_PersonSearchCanSelect, parameters, async connection =>
        {
            try
            {
                return await connection.ExecuteScalarAsync<int>(new CommandDefinition(
                    SQLQueries.EXEC_PersonSearchCanSelect, parameters, cancellationToken: cancellationToken)) == 1;
            }
            catch (SqlException) when (cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(cancellationToken);
            }
        });
    }
}
