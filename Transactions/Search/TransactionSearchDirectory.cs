using System.Data;
using System.Globalization;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Dapper;

namespace Clayzor.Lib.Entities.Transactions;

/// <summary>Серверная выдача, сортировка, пагинация и итоги поиска операций.</summary>
public sealed class TransactionSearchDirectory
{
    /// <summary>Читает страницу и итоги одним проверенным отбором на DS_doc.</summary>
    public static async Task<TransactionSearchPage> ReadPageAsync(DbManager documents, Employee currentUser,
        TransactionFilterNode? filter, string? searchText, IReadOnlyList<TransactionSort> sort,
        int pageNumber, int pageSize, CancellationToken cancellationToken = default)
    {
        if (pageNumber < 1 || pageSize is < 1 or > 999)
            throw new FormatException("Неверные параметры страницы.");
        var access = await TransactionAccess.ReadAsync(documents, currentUser, cancellationToken);
        if (!access.CanBrowse)
            throw new UnauthorizedAccessException("Нет доступа к финансовым операциям.");
        var root = filter;
        if (!string.IsNullOrEmpty(searchText))
        {
            var quick = TransactionLegacyFilter.Parse(new Dictionary<string, string?> { ["text"] = searchText });
            root = root is null ? quick : new TransactionFilterNode.Group(TransactionFilterLogic.And, [quick!, root]);
        }
        var args = new DynamicParameters();
        var where = TransactionFilter.BuildSql(root, args);
        var order = OrderBy(sort);
        args.Add("__start", (pageNumber - 1) * pageSize + 1);
        args.Add("__end", pageNumber * pageSize);
        var predicate = string.IsNullOrWhiteSpace(where) ? "" : " WHERE " + where;
        var totalPredicate = predicate + (predicate.Length == 0 ? " WHERE " : " AND ") + "(Amount IS NOT NULL OR AmountRub IS NOT NULL)";
        var sql = $"""
            SELECT COUNT(*) FROM ({SQLQueries.SELECT_ФинансовыеОперацииПоиск}) _src{predicate};
            SELECT CurrencyId, -- код валюты, включая 0
                   COALESCE(SUM(Amount),0) AS Amount, -- сумма за весь отбор
                   COALESCE(SUM(AmountRub),0) AS AmountRub -- рубли за весь отбор
            FROM ({SQLQueries.SELECT_ФинансовыеОперацииПоиск}) _src{totalPredicate}
            GROUP BY CurrencyId;
            SELECT * FROM (
                SELECT _src.*,ROW_NUMBER() OVER (ORDER BY {order}) AS _rn
                FROM ({SQLQueries.SELECT_ФинансовыеОперацииПоиск}) _src{predicate}
            ) _p
            WHERE _rn BETWEEN @__start AND @__end
            ORDER BY _rn;
            """;
        return await documents.RunAsync(sql, args, async connection =>
        {
            using var reader = await connection.QueryMultipleAsync(new CommandDefinition(sql, args,
                commandType: CommandType.Text, cancellationToken: cancellationToken));
            var total = await reader.ReadSingleAsync<int>();
            if (total > 10000)
                throw new FormatException("Количество найденных записей больше 10000. Уточните запрос.");
            var totals = (await reader.ReadAsync<TransactionCurrencyTotal>()).ToArray();
            var rows = (await reader.ReadAsync<TransactionSearchRow>()).ToArray();
            MaskProjects(access, rows);
            return new TransactionSearchPage { Rows = rows, Total = total, Totals = totals };
        });
    }

    /// <summary>Читает весь принятый отбор для печати или Excel без клиентской пагинации.</summary>
    public static async Task<TransactionSearchRow[]> ReadAllAsync(DbManager documents, Employee currentUser,
        TransactionFilterNode? filter, string? searchText, IReadOnlyList<TransactionSort> sort,
        IReadOnlyList<TransactionFilterField>? groupFields = null, CancellationToken cancellationToken = default)
    {
        var access = await TransactionAccess.ReadAsync(documents, currentUser, cancellationToken);
        if (!access.CanBrowse) throw new UnauthorizedAccessException("Нет доступа к финансовым операциям.");
        var args = new DynamicParameters();
        var where = BuildRoot(filter, searchText, args);
        var order = OrderBy(sort);
        if (groupFields is { Count: > 0 })
            order = string.Join(",", groupFields.Select(x => TransactionFilter.FieldSql(x) + " ASC")) + "," + order;
        var sql = $"SELECT * FROM ({SQLQueries.SELECT_ФинансовыеОперацииПоиск}) _src{(string.IsNullOrWhiteSpace(where) ? "" : " WHERE " + where)} ORDER BY {order}";
        var rows = (await documents.QueryRequiredAsync<TransactionSearchRow>(sql, args, cancellationToken)).ToArray();
        MaskProjects(access, rows);
        return rows;
    }

    /// <summary>Вычисляет группы и денежные итоги до пагинации.</summary>
    public static async Task<TransactionGroupAggregate[]> ReadAggregatesAsync(DbManager documents, Employee currentUser,
        IReadOnlyList<TransactionFilterField> fields, TransactionFilterNode? filter, string? searchText,
        IReadOnlyList<TransactionSort> sort, CancellationToken cancellationToken = default)
    {
        if (fields.Count == 0 || fields.Any(x => !Enum.IsDefined(x)))
            throw new FormatException("Недопустимые колонки группировки.");
        var access = await TransactionAccess.ReadAsync(documents, currentUser, cancellationToken);
        if (!access.CanBrowse) throw new UnauthorizedAccessException("Нет доступа к финансовым операциям.");
        if (!access.CanUseProjects && fields.Any(x => x is TransactionFilterField.ProjectBeforeId or
            TransactionFilterField.ProjectAfterId or TransactionFilterField.ProjectBeforeName or TransactionFilterField.ProjectAfterName))
            throw new UnauthorizedAccessException("Группировка по бизнес-проектам недоступна.");
        var args = new DynamicParameters();
        var where = BuildRoot(filter, searchText, args);
        var names = fields.Select(TransactionFilter.FieldSql).ToArray();
        var keys = string.Join(",", names.Select((x, i) => $"{x} AS K{i}"));
        var order = string.Join(",", names.Select((name, i) =>
        {
            var current = sort.FirstOrDefault(x => x.Field == fields[i]);
            return current is null ? name : name + (current.Descending ? " DESC" : " ASC");
        }));
        var sql = $"""
            SELECT {keys},COUNT(*) AS Cnt, -- число операций в группе
                   COALESCE(SUM(Amount),0) AS Amount, -- сумма по валюте группы
                   COALESCE(SUM(AmountRub),0) AS AmountRub -- рубли по группе
            FROM ({SQLQueries.SELECT_ФинансовыеОперацииПоиск}) _src
            {(string.IsNullOrWhiteSpace(where) ? "" : " WHERE " + where)}
            GROUP BY {string.Join(",", names)}
            ORDER BY {order}
            """;
        var rows = await documents.QueryRequiredAsync<dynamic>(sql, args, cancellationToken);
        return rows.Select(row =>
        {
            var data = (IReadOnlyDictionary<string, object?>)row;
            return new TransactionGroupAggregate
            {
                Keys = fields.Select((_, i) => data[$"K{i}"]).ToArray(),
                Count = Convert.ToInt32(data["Cnt"], CultureInfo.InvariantCulture),
                Amount = Convert.ToDecimal(data["Amount"], CultureInfo.InvariantCulture),
                AmountRub = Convert.ToDecimal(data["AmountRub"], CultureInfo.InvariantCulture)
            };
        }).ToArray();
    }

    /// <summary>Читает детальный диапазон одной группы на сервере.</summary>
    public static async Task<TransactionSearchRow[]> ReadRangeAsync(DbManager documents, Employee currentUser,
        TransactionFilterNode? filter, string? searchText, IReadOnlyList<TransactionSort> sort,
        int start, int end, CancellationToken cancellationToken = default)
    {
        if (start < 1 || end < start) return [];
        var access = await TransactionAccess.ReadAsync(documents, currentUser, cancellationToken);
        if (!access.CanBrowse) throw new UnauthorizedAccessException("Нет доступа к финансовым операциям.");
        var args = new DynamicParameters();
        var where = BuildRoot(filter, searchText, args);
        args.Add("__start", start);
        args.Add("__end", end);
        var sql = $"""
            SELECT * FROM (
                SELECT _src.*,ROW_NUMBER() OVER (ORDER BY {OrderBy(sort)}) AS _rn
                FROM ({SQLQueries.SELECT_ФинансовыеОперацииПоиск}) _src
                {(string.IsNullOrWhiteSpace(where) ? "" : " WHERE " + where)}
            ) _p WHERE _rn BETWEEN @__start AND @__end ORDER BY _rn
            """;
        var rows = (await documents.QueryRequiredAsync<TransactionSearchRow>(sql, args, cancellationToken)).ToArray();
        MaskProjects(access, rows);
        return rows;
    }

    private static string? BuildRoot(TransactionFilterNode? filter, string? searchText, DynamicParameters args)
    {
        var root = filter;
        if (!string.IsNullOrEmpty(searchText))
        {
            var quick = TransactionLegacyFilter.Parse(new Dictionary<string, string?> { ["text"] = searchText });
            root = root is null ? quick : new TransactionFilterNode.Group(TransactionFilterLogic.And, [quick!, root]);
        }
        return TransactionFilter.BuildSql(root, args);
    }

    /// <summary>Вычисляет итоги по валютам без пагинации и без ограничения исходных операций.</summary>
    public static async Task<TransactionCurrencyTotal[]> ReadTotalsAsync(DbManager documents, Employee currentUser,
        TransactionFilterNode? filter, string? searchText, CancellationToken cancellationToken = default)
    {
        var access = await TransactionAccess.ReadAsync(documents, currentUser, cancellationToken);
        if (!access.CanBrowse) throw new UnauthorizedAccessException("Нет доступа к финансовым операциям.");
        var args = new DynamicParameters();
        var where = BuildRoot(filter, searchText, args);
        var predicate = string.IsNullOrWhiteSpace(where) ? "" : " WHERE " + where;
        var sql = $"""
            SELECT CurrencyId,COALESCE(SUM(Amount),0) AS Amount,COALESCE(SUM(AmountRub),0) AS AmountRub
            FROM ({SQLQueries.SELECT_ФинансовыеОперацииПоиск}) _src{predicate}
            GROUP BY CurrencyId
            """;
        return (await documents.QueryRequiredAsync<TransactionCurrencyTotal>(sql, args, cancellationToken)).ToArray();
    }

    /// <summary>Возвращает уникальные значения колонки с тем же отбором и отдельным признаком NULL.</summary>
    public static async Task<(IReadOnlyList<object?> Values, bool Capped, bool HasBlanks, int Total)> DistinctAsync(
        DbManager documents, Employee currentUser, TransactionFilterField field, TransactionFilterNode? filter,
        string? searchText, int limit, CancellationToken cancellationToken = default)
    {
        if (limit < 1) throw new FormatException("Неверный лимит уникальных значений.");
        var access = await TransactionAccess.ReadAsync(documents, currentUser, cancellationToken);
        if (!access.CanBrowse) throw new UnauthorizedAccessException("Нет доступа к финансовым операциям.");
        if (!access.CanUseProjects && field is TransactionFilterField.ProjectBeforeId or TransactionFilterField.ProjectAfterId or
            TransactionFilterField.ProjectBeforeName or TransactionFilterField.ProjectAfterName)
            throw new UnauthorizedAccessException("Значения бизнес-проектов недоступны.");
        var root = filter;
        if (!string.IsNullOrEmpty(searchText))
        {
            var quick = TransactionLegacyFilter.Parse(new Dictionary<string, string?> { ["text"] = searchText });
            root = root is null ? quick : new TransactionFilterNode.Group(TransactionFilterLogic.And, [quick!, root]);
        }
        var args = new DynamicParameters();
        var where = TransactionFilter.BuildSql(root, args);
        var predicate = string.IsNullOrWhiteSpace(where) ? "" : " WHERE " + where;
        var name = TransactionFilter.FieldSql(field);
        var sql = $"SELECT DISTINCT {name} AS Value FROM ({SQLQueries.SELECT_ФинансовыеОперацииПоиск}) _src{predicate} ORDER BY {name}";
        var rows = (await documents.QueryRequiredAsync<dynamic>(sql, args, cancellationToken))
            .Select(row => (object?)row.Value).ToArray();
        var nonblank = rows.Where(x => x is not null && x as string != "").ToArray();
        return (nonblank.Length > limit ? [] : nonblank.Take(limit).ToArray(), nonblank.Length > limit,
            rows.Any(x => x is null || x as string == ""), nonblank.Length);
    }

    /// <summary>Очищает проектные реквизиты в уже материализованных строках при отзыве доступа к проектам.</summary>
    public static void MaskProjects(TransactionAccess access, IEnumerable<TransactionSearchRow> rows)
    {
        if (access.CanUseProjects) return;
        foreach (var row in rows)
        {
            row.ProjectBeforeId = null;
            row.ProjectAfterId = null;
            row.ProjectBeforeName = null;
            row.ProjectAfterName = null;
        }
    }

    private static string OrderBy(IReadOnlyList<TransactionSort> sort)
    {
        var fields = new List<string>();
        foreach (var item in sort)
        {
            if (!Enum.IsDefined(item.Field)) throw new FormatException("Недопустимая сортировка.");
            var name = item.Field switch
            {
                TransactionFilterField.Id => "Id",
                TransactionFilterField.Date => "Date",
                TransactionFilterField.ChangedAt => "ChangedAt",
                TransactionFilterField.Amount => "Amount",
                TransactionFilterField.AmountRub => "AmountRub",
                TransactionFilterField.CurrencyId => "CurrencyId",
                TransactionFilterField.TypeId => "TypeId",
                TransactionFilterField.GroupId => "GroupId",
                TransactionFilterField.PersonBeforeName => "PersonBeforeName",
                TransactionFilterField.PersonAfterName => "PersonAfterName",
                TransactionFilterField.ProjectBeforeName => "ProjectBeforeName",
                TransactionFilterField.ProjectAfterName => "ProjectAfterName",
                TransactionFilterField.StoreBeforeName => "StoreBeforeName",
                TransactionFilterField.StoreAfterName => "StoreAfterName",
                TransactionFilterField.ProofDocumentNumber => "ProofDocumentNumber",
                TransactionFilterField.Description => "Description",
                _ => item.Field.ToString()
            };
            fields.Add(name + (item.Descending ? " DESC" : " ASC"));
        }
        if (fields.Count == 0) fields.Add("Id DESC");
        if (!sort.Any(x => x.Field == TransactionFilterField.Id)) fields.Add("Id ASC");
        return string.Join(",", fields);
    }
}
