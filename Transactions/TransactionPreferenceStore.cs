using System.Data;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Dapper;

namespace Clayzor.Lib.Entities.Transactions;

/// <summary>Личные настройки поиска Transactions на DS_user.</summary>
public sealed class TransactionPreferenceStore
{
    /// <summary>Разрешённые ключи профиля поиска.</summary>
    public static readonly IReadOnlyList<string> Keys =
    [
        "TransactionType", "TransactionColumns", "TransactionPageSize"
    ];

    /// <summary>Читает только запрошенные ключи в заданной области CLID.</summary>
    public static async Task<IReadOnlyDictionary<string, string>> LoadAsync(DbManager users, int clid,
        CancellationToken cancellationToken = default)
    {
        if (clid < 0) throw new FormatException("Недопустимый CLID.");
        var rows = await users.QueryRequiredAsync<TransactionPreferenceRow>(SQLQueries.SELECT_StorePreferences,
            new { Clid = clid, Keys = Keys }, cancellationToken);
        return rows.GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.Last().Value ?? "", StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Записывает одно изменение после повторного подтверждения идентичности.</summary>
    public static async Task SaveAsync(DbManager users, int clid, string key, string value,
        string? windowsPrincipal, CancellationToken cancellationToken = default)
    {
        if (clid < 0 || !Keys.Contains(key, StringComparer.OrdinalIgnoreCase))
            throw new FormatException("Недопустимый параметр настройки.");
        var args = new { Clid = clid, Name = key, Value = value };
        await users.RunDbAsync<int>(SQLQueries.INSERT_PersonPreference, args, async connection =>
        {
            var current = await Employee.GetCurrentAsync(connection, null, windowsPrincipal, cancellationToken);
            if (current is null)
                throw new UnauthorizedAccessException("Сотрудник не подтверждён. Настройки не сохранены.");
            return await connection.ExecuteAsync(new CommandDefinition(SQLQueries.INSERT_PersonPreference, args,
                commandType: CommandType.Text, cancellationToken: cancellationToken));
        });
    }

    private sealed class TransactionPreferenceRow
    {
        public string Name { get; set; } = "";
        public string? Value { get; set; }
    }
}
