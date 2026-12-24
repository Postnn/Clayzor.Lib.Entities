using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Dapper;

namespace Clayzor.Lib.Entities.Stores;

/// <summary>Контекст окна поиска. Идентификатор сотрудника берётся из CurrentUser.</summary>
public sealed record StoreOwner(int Employee, int Client, bool Selection);

/// <summary>Чтение и запись одного изменения на DS_user.</summary>
public interface IStorePreferences
{
    /// <summary>Общие значения, затем личные для CLID.</summary>
    Task<IReadOnlyDictionary<string,string>> LoadAsync(StoreOwner owner, CancellationToken token);
    /// <summary>Сохранение одного известного параметра.</summary>
    Task SaveAsync(StoreOwner owner, string key, string value, CancellationToken token);
}

/// <summary>Тот же механизм vwНастройки, что и у Persons. Контекст SQL определяет владельца.</summary>
public sealed class StorePreferences(DbManager users, Employee actor, Func<Task<string?>>? principal = null) : IStorePreferences
{
    /// <summary>Совместимое чтение без поставщика principal. Запись по этому пути запрещена.</summary>
    public StorePreferences(DbManager users, Employee actor) : this(users, actor, null) { }

    private sealed class Row
    {
        public string Name { get; set; } = "";
        public string? Value { get; set; }
        public string? Inherited { get; set; }
    }

    internal sealed class Snapshot() : Dictionary<string,string>(StringComparer.OrdinalIgnoreCase)
    {
        internal string? InheritedChecks { get; set; }
    }

    private void Check(StoreOwner owner)
    {
        if (actor.Id <= 0 || owner.Employee != actor.Id || owner.Client < 0)
            throw new UnauthorizedAccessException("Недоступны настройки склада.");
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyDictionary<string,string>> LoadAsync(StoreOwner owner, CancellationToken token)
    {
        Check(owner);
        var keys = StorePreferenceSession.Keys(owner.Selection);
        var result = new Snapshot();
        foreach (var row in await users.QueryRequiredAsync<Row>(SQLQueries.SELECT_StorePreferences,
            new { Clid = owner.Client, Keys = keys }, token))
        {
            if (row.Value != null && keys.Contains(row.Name)) result[row.Name] = row.Value;
            if (row.Name == "StoreSrchChecked") result.InheritedChecks = row.Inherited;
        }
        return result;
    }

    /// <inheritdoc/>
    public async Task SaveAsync(StoreOwner owner, string key, string value, CancellationToken token)
    {
        Check(owner);
        if (owner.Selection || !StorePreferenceSession.Keys(false).Contains(key))
            throw new InvalidOperationException("Запись параметра запрещена.");
        var args = new { Clid = owner.Client, Name = key, Value = value };
        if (principal == null) throw new UnauthorizedAccessException("Не подтверждён сотрудник.");
        var login = await principal();
        await users.RunDbAsync(SQLQueries.INSERT_PersonPreference, args, async connection =>
        {
            var current = await Employee.GetCurrentAsync(connection,null,login,token);
            // За время SELECT серверная идентичность могла измениться независимо от SQL-ответа.
            if (current?.Id != owner.Employee ||
                !string.Equals(login,await principal(),StringComparison.OrdinalIgnoreCase))
                throw new UnauthorizedAccessException("Сотрудник изменился. Настройки не сохранены.");
            return await connection.ExecuteAsync(new CommandDefinition(SQLQueries.INSERT_PersonPreference, args, cancellationToken: token));
        });
    }
}

/// <summary>Ревизия настроек одного экземпляра формы.</summary>
public sealed class StorePreferenceSession(IStorePreferences data)
{
    internal static string[] Keys(bool selection) => selection ? ["StoreSrchFields"] :
        new[] { "Text","Stores","Valid","Type","Storage","Name","Iban","Keeper","Manager","MngrDpt","Rsrc","Agrmnt","Dprt","Descr" }
            .SelectMany(x => new[] { "StoreSrch" + x, "StoreSrch" + x + "Mode" })
            .Concat(["StoreSrchFields","StoreSrchChecked","StoreSrchResults","StoreSrchSort","StoreSrchQuery","StoreRprtType"]).ToArray();

    /// <summary>Восстановление значения контрола из формата V4. Неизвестный код сохраняется без потерь.</summary>
    public static int Decode(int stored, bool text) => (stored, text) switch
    {
        (10021,true) => 10010, (>=11 and <=24,true) => stored - 11,
        (>=1 and <=4,false) => stored - 1, _ => stored
    };

    /// <summary>Запись изменённого значения контрола.</summary>
    public static int Encode(int raw, bool text) => (raw, text) switch
    {
        (10010,true) => 10021, (>=0 and <=13,true) => raw + 11,
        (>=0 and <=3,false) => raw + 1, _ => raw
    };

    /// <summary>Первичные ключи сортировки в порядке выбора. Повреждённую строку заменяет сортировка по умолчанию.</summary>
    public static string Sort(string value)
    {
        var fields = new List<string>();
        foreach (var pair in value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var words = pair.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words[0].StartsWith("Склады.",StringComparison.Ordinal)) words[0] = words[0]["Склады.".Length..];
            if (words.Length != 2 || words[1] is not ("ASC" or "DESC") ||
                !SQLQueries.StoreSortFields.ContainsKey(words[0])) return "";
            if (!fields.Any(x => x.StartsWith(words[0] + " ", StringComparison.Ordinal))) fields.Add(string.Join(" ", words));
            if (fields.Count == 4) break;
        }
        return string.Join(", ", fields);
    }

    private int _version;
    private StoreOwner? _owner;
    private readonly Dictionary<string,string> _changes = [];
    private bool _saving, _uncertain;
    /// <summary>Удаление последнего флага восстановило бы непустой общий отбор.</summary>
    public bool InheritsChecks { get; private set; }

    /// <summary>Принятые значения, включая намеренную пустую строку.</summary>
    public IReadOnlyDictionary<string,string> Values { get; private set; } = new Dictionary<string,string>();

    /// <summary>Отклоняет поздний ответ, даже при повторении CLID.</summary>
    public async Task<bool> OpenAsync(StoreOwner owner, CancellationToken token = default)
    {
        if (_saving || _changes.Count != 0 || _uncertain) throw new InvalidOperationException("Настройки не сохранены.");
        var version = ++_version;
        _owner = null;
        Values = new Dictionary<string,string>();
        IReadOnlyDictionary<string,string> rows;
        try { rows = await data.LoadAsync(owner, token); }
        catch (Exception) when (version != _version) { return false; }
        if (version != _version || token.IsCancellationRequested) return false;
        InheritsChecks = rows is StorePreferences.Snapshot snapshot && !string.IsNullOrWhiteSpace(snapshot.InheritedChecks);
        Values = rows.Where(x => Keys(owner.Selection).Contains(x.Key)).ToDictionary();
        _owner = owner;
        return true;
    }

    /// <summary>Только явное изменение в обычном каталоге.</summary>
    public void Edit(string key, string value)
    {
        if (_owner is not { Selection:false } || _saving || _uncertain || !Keys(false).Contains(key)) return;
        if (key == "StoreSrchSort")
        {
            var normalized = Sort(value);
            if (value.Length > 0 && normalized.Length == 0) return;
            value = normalized;
        }
        if (Values.GetValueOrDefault(key) == value) _changes.Remove(key);
        else _changes[key] = value;
    }

    /// <summary>Одна запись каждой правки. Не повторяет запись при неизвестном исходе.</summary>
    public async Task PageCloseAsync(CancellationToken token = default)
    {
        if (_owner is not { Selection:false } owner || _saving || _uncertain) return;
        _saving = true;
        try
        {
            foreach (var pair in _changes.ToArray())
            {
                token.ThrowIfCancellationRequested();
                _uncertain = true;
                await data.SaveAsync(owner, pair.Key, pair.Value, token);
                _uncertain = false;
                Values = new Dictionary<string,string>(Values) { [pair.Key] = pair.Value };
                _changes.Remove(pair.Key);
            }
        }
        finally { _saving = false; }
    }
}
