using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Entities.Inventory;

/// <summary>Ответ процедуры состояния учётной записи.</summary>
public sealed class EmployeeAccountStatus
{
    /// <summary>Признак блокировки.</summary>
    public int? IsAccountLocked { get; set; }
    /// <summary>Время последнего изменения пароля.</summary>
    public DateTime? PwdLastSet { get; set; }
    /// <summary>Срок действия пароля.</summary>
    public DateTime? PwdExpires { get; set; }
}

/// <summary>Операции с учётной записью для редактора дополнительных сведений.</summary>
public sealed class EmployeeAccount(DbManager db)
{
    private sealed class Features
    {
        /// <summary>Процедура чтения статуса.</summary>
        public int? StatusProc { get; set; }
        /// <summary>Процедура разблокировки.</summary>
        public int? UnlockProc { get; set; }
        /// <summary>Представление каталога.</summary>
        public int? DirectoryView { get; set; }
    }

    /// <summary>Проверенное состояние и доступность команд на текущем сервере.</summary>
    public sealed record Snapshot(EmployeeAccountStatus? Status, string? Ou, bool CanUnlock, string? Warning);

    internal static bool Allowed(Employee actor, EmployeeFields target) => target.AccountDisabled.HasValue &&
        (actor.HasRole(Роли.Дежурный_инженер) || actor.HasRole(Роли.Сотрудник_службы_поддержки_пользователей));

    internal static bool CanReadOu(int operatorId, string? login) =>
        operatorId == 1 && !string.IsNullOrWhiteSpace(login); // КодыСотрудников.Анисимов в V4

    /// <summary>Перечитывает состояние без сохранения полей редактора.</summary>
    public async Task<Snapshot> ReadAsync(EmployeeFields target, Employee? actor)
    {
        if (!target.AccountDisabled.HasValue && !CanReadOu(actor?.Id ?? 0, target.Login))
            return new(null, null, false, null);
        var features = (await db.QueryRequiredAsync<Features>(SQLQueries.SELECT_UserAccountFeatures)).Single();
        string? ou = null;
        if (features.DirectoryView.HasValue && CanReadOu(actor?.Id ?? 0, target.Login))
        {
            var path = (await db.QueryRequiredAsync<string>(SQLQueries.SELECT_UserOu, new { target.Login })).SingleOrDefault();
            if (path != null)
                ou = string.Join(", ", path.Split(',', StringSplitOptions.TrimEntries)
                    .Where(s => s.StartsWith("OU=", StringComparison.OrdinalIgnoreCase)));
        }
        if (!target.AccountDisabled.HasValue) return new(null, ou, false, null);
        if (!features.StatusProc.HasValue)
            return new(null, ou, false, "Проверка состояния учётной записи недоступна на сервере.");
        var rows = (await db.QueryRequiredStoredProcAsync<EmployeeAccountStatus>(
            SQLQueries.SP_UserGetStatus, new { КодСотрудника = target.Id })).ToArray();
        return new(rows.Length == 1 ? rows[0] : null, ou,
            features.UnlockProc.HasValue && actor != null && Allowed(actor, target), null);
    }

    /// <summary>Проверяет права и наличие аккаунта непосредственно перед вызовом процедуры.</summary>
    public async Task<bool> UnlockAsync(string? principal, int operatorId, int id)
    {
        var actor = await Employee.GetCurrentWithRolesAsync(db, principal);
        var target = await EmployeeFields.ReadAsync(db, id);
        return await TryUnlockAsync(actor, operatorId, target, key =>
            db.ExecuteAsync(SQLQueries.SP_UserUnlock, new { КодСотрудника = key }));
    }

    internal static async Task<bool> TryUnlockAsync(Employee? actor, int operatorId, EmployeeFields? target, Func<int, Task> execute)
    {
        if (actor == null || actor.Id != operatorId || target == null || !Allowed(actor, target)) return false;
        await execute(target.Id);
        return true;
    }
}
