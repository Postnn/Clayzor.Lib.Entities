using System.Runtime.CompilerServices;
using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Разрешает историческую запись физлица только для явно зарегистрированного изолированного транспорта.</summary>
internal static class PersonHistoricalWriteGate
{
    private static readonly ConditionalWeakTable<DbManager, object> IsolatedManagers = new();

    internal static void RegisterIsolated(DbManager db)
    {
        ArgumentNullException.ThrowIfNull(db);
        IsolatedManagers.GetValue(db, static _ => new object());
    }

    internal static bool IsAllowed(DbManager db) =>
        db is not null && IsolatedManagers.TryGetValue(db, out _);
}
