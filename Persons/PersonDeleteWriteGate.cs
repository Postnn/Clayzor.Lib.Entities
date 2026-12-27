using System.Runtime.CompilerServices;
using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Разрешение удаления лиц только на явно зарегистрированном изолированном транспорте.</summary>
internal static class PersonDeleteWriteGate
{
    private static readonly ConditionalWeakTable<DbManager, object> Registrations = new();

    /// <summary>Регистрирует изолированный DbManager для проверки удаления.</summary>
    internal static void RegisterIsolated(DbManager db) => Registrations.AddOrUpdate(db, new object());

    /// <summary>Проверяет наличие изолированной регистрации.</summary>
    internal static bool IsAllowed(DbManager db) => Registrations.TryGetValue(db, out _);
}
