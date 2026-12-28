using System.Data;
using System.Globalization;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.DynamicGrid;
using Dapper;

namespace Clayzor.Lib.Entities.Inventory;

/// <summary>Сотрудник и общий сотрудник в выдаче штатной процедуры.</summary>
public sealed record EmployeeSearchRow(int Id, string Name, int? SharedId, string? SharedName);

/// <summary>Строка дерева организаций для формирования ответа совместимого клиента.</summary>
public sealed class EmployeeOrganisationRow
{
    /// <summary>Ключ подразделения.</summary>
    public int Id { get; set; }

    /// <summary>Название организации или подразделения.</summary>
    public string Name { get; set; } = "";

    /// <summary>Родительское подразделение, если оно есть.</summary>
    public int? Parent { get; set; }
}

/// <summary>Подпись сотрудника для списка выбора.</summary>
public sealed class EmployeeSearchName
{
    /// <summary>Идентификатор сотрудника.</summary>
    public int Id { get; set; }

    /// <summary>Имя сотрудника.</summary>
    public string Name { get; set; } = "";

}

/// <summary>Чтение результатов поиска сотрудников через общий DbManager.</summary>
public static class EmployeeSearchData
{
    /// <summary>Максимальная длина параметра поиска штатной процедуры.</summary>
    public const int SearchLength = 200;
    private const string IncludeChildrenParameter = "UserSubOrganisations";
    private const string OrganisationTreeParameter = "UsersTreeState";
    private static readonly string LoadSettingSql = ClayGridUserParamsData.BuildLoadSql("vwНастройки", new ClayGridSchemaMap(), 1);
    private static readonly string SaveSettingSql = ClayGridUserParamsData.BuildInsertSql("vwНастройки", new ClayGridSchemaMap());

    /// <summary>Ищет сотрудников по имени или подразделению и учитывает режим включения подчинённых.</summary>
    public static async Task<IReadOnlyList<EmployeeSearchRow>> SearchAsync(DbManager db, string text, int? department,
        string? userState, bool includeChildren, CancellationToken ct = default)
    {
        if (department is <= 0 || department is null && string.IsNullOrWhiteSpace(text))
            return [];

        var state = int.TryParse(userState, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) && count > 0
            ? "012345"[..Math.Min(count, 6)]
            : null;
        var args = new DynamicParameters();
        args.Add("Search", text.Length <= SearchLength ? text : text[..SearchLength], DbType.AnsiString, size: SearchLength);
        args.Add("КодПодразделения", department, DbType.Int32);
        args.Add("Состояние", state, DbType.AnsiString, size: 6);
        if (department.HasValue)
            args.Add("ВключаяПодчиненныеПодразделения", (byte)(includeChildren ? 1 : 0), DbType.Byte);

        var rows = await db.QueryRequiredStoredProcAsync<dynamic>(SQLQueries.SP_Сотрудники_Поиск, args, ct);
        var matches = rows.Cast<IDictionary<string, object?>>().Select(row => new EmployeeSearchRow(
            Convert.ToInt32(row["КодСотрудника"], CultureInfo.InvariantCulture),
            Convert.ToString(row["Сотрудник"], CultureInfo.CurrentCulture) ?? "",
            row.TryGetValue("КодОбщегоСотрудника", out var sharedId) && sharedId is int id && id > 0 ? id : null,
            row.TryGetValue("ОбщийСотрудник", out var name) ? Convert.ToString(name, CultureInfo.CurrentCulture) : null)).ToArray();

        // The legacy procedure can return Cyrillic as literal question marks in its varchar columns.
        // Preserve the returned keys and order, and read affected labels from the directory in one batch.
        var ids = matches.Where(row => HasDamagedName(row.Name)).Select(row => row.Id)
            .Concat(matches.Where(row => row.SharedId.HasValue && HasDamagedName(row.SharedName))
                .Select(row => row.SharedId.GetValueOrDefault()));
        var directory = (await ReadNamesAsync(db, ids, ct)).ToDictionary(row => row.Id);
        return matches.Select(row => row with
        {
            Name = HasDamagedName(row.Name) ? DirectoryLabel(row.Id, directory) : row.Name,
            SharedName = row.SharedId is int shared && HasDamagedName(row.SharedName)
                ? DirectoryLabel(shared, directory) : row.SharedName,
        }).ToArray();
    }

    private sealed class Candidate
    {
        public int Id { get; set; }
        public bool Colleague { get; set; }
    }

    /// <summary>Уточнение результата процедуры по лицу заказчика, наличию логина и коллегам. Применяется до показа страницы.</summary>
    public static async Task<IReadOnlyList<EmployeeSearchRow>> FilterCandidatesAsync(DbManager users,
        IReadOnlyList<EmployeeSearchRow> rows,bool requireLogin,bool colleaguesFirst,int? company,
        CancellationToken ct=default)
    {
        if (company is <=0) return [];
        if (!requireLogin && !colleaguesFirst && company==null) return rows;
        Dictionary<int,bool> allowed=[];
        foreach (var ids in rows.Select(x=>x.Id).Distinct().Chunk(1000))
        {
            var candidates=await users.QueryRequiredAsync<Candidate>(SQLQueries.EmployeeCandidates,
                new { Ids=ids,Login=requireLogin,Company=company },ct);
            foreach (var item in candidates) allowed.Add(item.Id,item.Colleague);
        }
        // Вход уже упорядочен по ФИО. OrderBy сохраняет порядок внутри каждого приоритета.
        return rows.Where(row=>allowed.ContainsKey(row.Id)).OrderByDescending(row=>colleaguesFirst && allowed[row.Id]).ToArray();
    }

    private static bool HasDamagedName(string? name) => name?.Contains("??", StringComparison.Ordinal) == true;

    private static string DirectoryLabel(int id, Dictionary<int, EmployeeSearchName> directory)
    {
        var name = directory.GetValueOrDefault(id)?.Name;
        return !string.IsNullOrWhiteSpace(name) && !HasDamagedName(name)
            ? name
            : FormattableString.Invariant($"#{id}");
    }

    /// <summary>Возвращает подписи доступных сотрудников по списку кодов.</summary>
    public static async Task<IReadOnlyList<EmployeeSearchName>> ReadNamesAsync(DbManager db, IEnumerable<int> ids,
        CancellationToken ct = default)
    {
        var keys = ids.Where(id => id > 0).Distinct().ToArray();
        var rows = new List<EmployeeSearchName>();
        foreach (var chunk in keys.Chunk(1000))
            rows.AddRange(await db.QueryRequiredAsync<EmployeeSearchName>(
                SQLQueries.SELECT_СотрудникиДляПоискаПоСписку, new { Ids = chunk }, ct));
        return rows;
    }

    /// <summary>Читает признак включения подчинённых из личных настроек текущего SQL-пользователя.</summary>
    public static async Task<bool> ReadIncludeChildrenAsync(DbManager db, int clid, CancellationToken ct = default)
        => !bool.TryParse(await ReadSettingAsync(db, clid, IncludeChildrenParameter, ct), out var included) || included;

    /// <summary>Сохраняет признак включения подчинённых в личных настройках текущего SQL-пользователя.</summary>
    public static Task SaveIncludeChildrenAsync(DbManager db, int clid, bool include, CancellationToken ct = default) =>
        SaveSettingAsync(db, clid, IncludeChildrenParameter, include ? "true" : "false", ct);

    /// <summary>Читает узлы для старого клиента из того же источника, что и современное дерево.</summary>
    public static Task<IEnumerable<EmployeeOrganisationRow>> ReadOrganisationsAsync(DbManager db, CancellationToken ct = default) =>
        db.QueryRequiredAsync<EmployeeOrganisationRow>(SQLQueries.SELECT_УзлыОрганизаций, cancellationToken: ct);

    /// <summary>Читает личное состояние дерева организаций для текущего SQL-пользователя.</summary>
    public static Task<string?> ReadOrganisationStateAsync(DbManager db, int clid, CancellationToken ct = default) =>
        ReadSettingAsync(db, clid, OrganisationTreeParameter, ct);

    /// <summary>Сохраняет личное состояние дерева организаций для текущего SQL-пользователя.</summary>
    public static async Task SaveOrganisationStateAsync(DbManager db, int clid, string value, CancellationToken ct = default)
    {
        await SaveSettingAsync(db, clid, OrganisationTreeParameter, value, ct);
        if (!string.Equals(await ReadOrganisationStateAsync(db, clid, ct), value, StringComparison.Ordinal))
            throw new InvalidOperationException("База не подтвердила сохранение состояния дерева организаций.");
    }

    private static async Task<string?> ReadSettingAsync(DbManager db, int clid, string name, CancellationToken ct)
    {
        var rows = await db.QueryRequiredAsync<(string Name, string Value)>(
            LoadSettingSql, new { clid, shid = 0, n0 = name }, ct);
        return rows.SingleOrDefault().Value;
    }

    private static Task SaveSettingAsync(DbManager db, int clid, string name, string value, CancellationToken ct) =>
        DynamicSql.ExecuteAsync(db, SaveSettingSql, new { clid, shid = 0, name, value }, ct: ct);
}
