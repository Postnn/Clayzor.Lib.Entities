using System.Globalization;
using Clayzor.Lib.DALC;
using Dapper;

namespace Clayzor.Lib.Entities.Locations;

/// <summary>Read-only доступ Search к расположениям и связанным спискам.</summary>
public static class LocationSearchData
{
    /// <summary>Проверяет выбранные узлы по тому же представлению, что и дерево.</summary>
    public static async Task<LocationTreeRow[]> ChoicesAsync(DbManager db, int[] ids, CancellationToken ct)
    {
        if (ids.Length == 0) return [];
        if (ids.Length > 1000) throw new FormatException("Слишком много расположений.");
        return (await db.QueryRequiredAsync<LocationTreeRow>(SQLQueries.LocationChoices, new { Ids = ids }, ct)).ToArray();
    }

    /// <summary>Загружает видимый уровень дерева.</summary>
    public static Task<IEnumerable<LocationTreeRow>> ReadTreeLevelAsync(DbManager db, int? parentId, CancellationToken ct) =>
        db.QueryRequiredAsync<LocationTreeRow>(SQLQueries.SELECT_LocationsTreeLevel, new { ParentId = parentId }, ct);

    /// <summary>Загружает полный счётчик и проекцию фильтра дерева.</summary>
    public static async Task<LocationTreeSearch> ReadTreeFilterAsync(
        DbManager db, string predicate, DynamicParameters parameters, int limit, CancellationToken ct)
    {
        var args = new DynamicParameters(parameters);
        args.Add("Limit", limit);
        return await db.RunDbAsync(async connection =>
        {
            using var result = await connection.QueryMultipleAsync(new CommandDefinition(
                SQLQueries.SELECT_LocationsTreeFilter(predicate), args, cancellationToken: ct));
            var total = await result.ReadSingleAsync<int>();
            var rows = (await result.ReadAsync<LocationTreeRow>()).AsList();
            return new LocationTreeSearch(total, rows);
        });
    }

    /// <summary>Возвращает цепочку предков и сам выбранный узел.</summary>
    public static async Task<IReadOnlyList<string>> ReadPathAsync(DbManager db, int id, CancellationToken ct) =>
        (await db.QueryRequiredAsync<int>(SQLQueries.SELECT_LocationsTreePath, new { Id = id }, ct))
        .Select(key => key.ToString(CultureInfo.InvariantCulture)).ToArray();

    /// <summary>Разрешает код розетки в код её расположения.</summary>
    public static async Task<int?> ResolveSocketLocationAsync(DbManager db, int socketId, CancellationToken ct) =>
        (await db.QueryRequiredAsync<int>(SQLQueries.SELECT_LocationSocketLocation, new { Id = socketId }, ct)).FirstOrDefault();

    /// <summary>Читает карточку расположения.</summary>
    public static async Task<LocationDetails?> ReadLocationAsync(DbManager db, int id, CancellationToken ct) =>
        (await db.QueryRequiredAsync<LocationDetails>(SQLQueries.SELECT_LocationDetails, new { Id = id }, ct)).SingleOrDefault();

    /// <summary>Читает ближайший принтер.</summary>
    public static async Task<LocationNearestPrinter?> ReadNearestPrinterAsync(DbManager db, int left, int right, CancellationToken ct) =>
        (await db.QueryRequiredAsync<LocationNearestPrinter>(SQLQueries.SELECT_LocationNearestPrinter, new { L = left, R = right }, ct)).FirstOrDefault();

    /// <summary>Читает работающих сотрудников для tooltip.</summary>
    public static Task<IEnumerable<LocationWorkingEmployee>> ReadWorkingEmployeesAsync(DbManager db, int id, CancellationToken ct) =>
        db.QueryRequiredAsync<LocationWorkingEmployee>(SQLQueries.SELECT_LocationWorkingEmployees, new { LocationId = id }, ct);

    /// <summary>Читает личное состояние дерева.</summary>
    public static async Task<LocationViewState?> LoadViewStateAsync(DbManager db, int clid, CancellationToken ct) =>
        LocationViewState.Read((await db.QueryRequiredAsync<string>(SQLQueries.SELECT_LocationViewState, new { Clid = clid }, ct)).SingleOrDefault());

    /// <summary>Сохраняет личное состояние дерева через существующее представление настроек.</summary>
    public static Task SaveViewStateAsync(DbManager db, int clid, LocationViewState state, CancellationToken ct) =>
        db.RunDbAsync(connection => connection.ExecuteAsync(new CommandDefinition(SQLQueries.INSERT_LocationViewState,
            new { Clid = clid, Value = state.Serialize() }, cancellationToken: ct)));

    /// <summary>Загружает страницу розеток.</summary>
    public static Task<LocationGridPage<LocationSocketRow>> ReadSocketsAsync(DbManager db, int id, string orderBy, int page, int size, CancellationToken ct) =>
        ReadPageAsync<LocationSocketRow>(db, SQLQueries.SELECT_LocationSockets, id, orderBy, page, size, null, null, ct);

    /// <summary>Загружает страницу локальной сети.</summary>
    public static Task<LocationGridPage<LocationNetworkRow>> ReadNetworkAsync(
        DbManager db, int id, string orderBy, int page, int size, string? whereClause, DynamicParameters? parameters, CancellationToken ct) =>
        ReadPageAsync<LocationNetworkRow>(db, SQLQueries.SELECT_LocationNetwork, id, orderBy, page, size, whereClause, parameters, ct);

    /// <summary>Загружает ссылки подключённого оборудования одним запросом для всей локальной сети.</summary>
    public static Task<IEnumerable<LocationConnectedEquipmentRow>> ReadConnectedEquipmentAsync(
        DbManager db, int id, CancellationToken ct) =>
        db.QueryRequiredAsync<LocationConnectedEquipmentRow>(SQLQueries.SELECT_LocationConnectedEquipment,
            new { LocationId = id }, ct);

    /// <summary>Загружает страницу сотрудников.</summary>
    public static Task<LocationGridPage<LocationEmployeeRow>> ReadEmployeesAsync(
        DbManager db, int id, string orderBy, int page, int size, string? whereClause, DynamicParameters? parameters, CancellationToken ct) =>
        ReadPageAsync<LocationEmployeeRow>(db, SQLQueries.SELECT_LocationEmployees, id, orderBy, page, size, whereClause, parameters, ct);

    /// <summary>Загружает страницу оборудования.</summary>
    public static Task<LocationGridPage<LocationEquipmentRow>> ReadEquipmentAsync(
        DbManager db, int id, string orderBy, int page, int size, string? whereClause, DynamicParameters? parameters, CancellationToken ct) =>
        ReadPageAsync<LocationEquipmentRow>(db, SQLQueries.SELECT_LocationEquipment, id, orderBy, page, size, whereClause, parameters, ct);

    /// <summary>Загружает страницу расположений лиц с legacy permission fallback.</summary>
    public static Task<LocationGridPage<LocationPersonRow>> ReadPersonsAsync(DbManager db, int id, string orderBy, int page, int size, CancellationToken ct) =>
        ReadPageAsync<LocationPersonRow>(db, SQLQueries.SELECT_LocationPersons, id, orderBy, page, size, null, null, ct);

    /// <summary>Читает уникальные значения колонки локальной сети для фильтра по значению.</summary>
    public static Task<IReadOnlyList<object?>> ReadNetworkDistinctValuesAsync(
        DbManager db, int id, string column, int take, string? whereClause, DynamicParameters? parameters, CancellationToken ct) =>
        ReadDistinctValuesAsync(db, SQLQueries.SELECT_LocationNetwork, id, column, take, whereClause, parameters, ct);

    /// <summary>Читает уникальные значения колонки сотрудников для фильтра по значению.</summary>
    public static Task<IReadOnlyList<object?>> ReadEmployeeDistinctValuesAsync(
        DbManager db, int id, string column, int take, string? whereClause, DynamicParameters? parameters, CancellationToken ct) =>
        ReadDistinctValuesAsync(db, SQLQueries.SELECT_LocationEmployees, id, column, take, whereClause, parameters, ct);

    /// <summary>Читает уникальные значения колонки оборудования для фильтра по значению.</summary>
    public static Task<IReadOnlyList<object?>> ReadEquipmentDistinctValuesAsync(
        DbManager db, int id, string column, int take, string? whereClause, DynamicParameters? parameters, CancellationToken ct) =>
        ReadDistinctValuesAsync(db, SQLQueries.SELECT_LocationEquipment, id, column, take, whereClause, parameters, ct);

    /// <summary>Строит SQL Server 2008 R2 страницу над подтверждённым источником.</summary>
    public static string BuildPageSql(string sourceSql, string orderBy, string? whereClause = null)
    {
        var source = sourceSql.Trim().TrimEnd(';');
        var where = string.IsNullOrWhiteSpace(whereClause) ? "" : $"WHERE {whereClause}";
        return $"""
        SELECT * FROM (
            SELECT _src.*, ROW_NUMBER() OVER (ORDER BY {orderBy}) AS _rn
            FROM ({source}) _src
            {where}
        ) _p WHERE _rn BETWEEN @__start AND @__end ORDER BY _rn;
        """;
    }

    private static async Task<LocationGridPage<T>> ReadPageAsync<T>(
        DbManager db, string sourceSql, int id, string orderBy, int page, int size,
        string? whereClause, DynamicParameters? parameters, CancellationToken ct)
    {
        page = Math.Max(1, page);
        size = Math.Clamp(size, 1, 999);
        parameters ??= new DynamicParameters();
        parameters.Add("LocationId", id);
        // Розетка может дать несколько строк после обоих LEFT JOIN.
        var keys = typeof(T) == typeof(LocationSocketRow) ? new[] { "Id", "PhoneId", "NetworkId" }
            : typeof(T) == typeof(LocationEmployeeRow) ? ["Id", "PrinterLocationId"]
            : typeof(T) == typeof(LocationEquipmentRow) ? ["Id", "EmployeeId", "Equipment", "LocationNotes"]
            : new[] { "Id" };
        var ordered = orderBy.Split(',', StringSplitOptions.TrimEntries)
            .Select(part => part.Split(' ')[0]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        orderBy = string.Join(", ", new[] { orderBy }.Concat(keys.Where(key => !ordered.Contains(key))));
        var countSql = SQLQueries.SELECT_LocationGridCount(sourceSql.Trim().TrimEnd(';'), whereClause);
        var pageSql = BuildPageSql(sourceSql, orderBy, whereClause);
        // Между COUNT и SELECT выдача может измениться. Один пересчёт с новыми границами.
        for (var attempt = 0; attempt < 2; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            var total = (await db.QueryRequiredAsync<int>(countSql, parameters, ct)).Single();
            ct.ThrowIfCancellationRequested();
            if (attempt > 0) page = Math.Min(page, total > 0 ? (total - 1) / size + 1 : 1);
            long offset = (page - 1L) * size;
            parameters.Add("__start", offset + 1);
            parameters.Add("__end", offset + size);
            var rows = (await db.QueryRequiredAsync<T>(pageSql, parameters, ct)).AsList();
            ct.ThrowIfCancellationRequested();
            if (total == 0 ? rows.Count == 0 : offset < total && rows.Count == Math.Min(size, total - offset))
                return new(rows, total);
        }
        throw new LocationRuleException("Состав списка изменился во время загрузки. Повторите загрузку.");
    }

    private static async Task<IReadOnlyList<object?>> ReadDistinctValuesAsync(
        DbManager db, string sourceSql, int id, string column, int take,
        string? whereClause, DynamicParameters? parameters, CancellationToken ct)
    {
        if (!AllowedDistinctColumns.Contains(column))
            throw new ArgumentException("Недопустимая колонка фильтра по значению.", nameof(column));
        parameters ??= new DynamicParameters();
        parameters.Add("LocationId", id);
        var rows = await db.QueryRequiredAsync<dynamic>(
            SQLQueries.SELECT_LocationDistinctValues(sourceSql, column, whereClause, take), parameters, ct);
        return rows.Select(row =>
        {
            var value = ((IDictionary<string, object>)row)["Value"];
            return column == "IsIt" ? Convert.ToBoolean(value, CultureInfo.InvariantCulture) : value;
        }).ToList();
    }

    private static readonly HashSet<string> AllowedDistinctColumns = new(StringComparer.OrdinalIgnoreCase)
    {
        "Employee", "State", "DefaultPrinter", "Equipment", "NetworkName", "LocationNotes", "IsIt",
        "Stack", "Port", "SocketName", "Connected", "Notes", "ChangedByName", "ChangedAt",
    };
}
