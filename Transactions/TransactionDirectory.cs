using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;

namespace Clayzor.Lib.Entities.Transactions;

/// <summary>Чтение финансовых операций и свежих разрешений через DS_doc и DS_user.</summary>
public class TransactionDirectory
{
    /// <summary>Возвращает свежие права после повторного определения текущего сотрудника.</summary>
    public virtual async Task<TransactionAccess> AccessAsync(DbManager documents, DbManager users,
        string? windowsPrincipal, CancellationToken cancellationToken = default)
    {
        var current = await Employee.GetCurrentWithRolesAsync(users, windowsPrincipal, cancellationToken);
        if (current is null)
            throw new UnauthorizedAccessException("Не удалось определить сотрудника.");
        return await TransactionAccess.ReadAsync(documents, current, cancellationToken);
    }

    /// <summary>Читает текущий набор по подтверждению для плана замены без записи.</summary>
    public virtual async Task<IReadOnlyList<FinancialTransaction>> ByProofAsync(DbManager documents, DbManager users,
        string? windowsPrincipal, int proofId, CancellationToken cancellationToken = default)
    {
        if (proofId <= 0) throw new FormatException("Некорректный код подтверждения.");
        if (!(await AccessAsync(documents, users, windowsPrincipal, cancellationToken)).CanBrowse)
            throw new UnauthorizedAccessException("Нет доступа к финансовым операциям.");
        var rows = await documents.QueryRequiredAsync<FinancialTransaction>(SQLQueries.SELECT_ФинансовыеОперацииПоПодтверждению,
            new { Id = proofId }, cancellationToken);
        return rows.ToArray();
    }

    /// <summary>Читает существующую операцию для уже подтверждённого сотрудника и свежего снимка прав.</summary>
    public virtual async Task<FinancialTransaction?> GetAsync(DbManager documents, Employee current,
        TransactionAccess access, int id, CancellationToken cancellationToken = default)
    {
        if (current.Id <= 0 || id <= 0 || !access.CanBrowse) return null;
        var rows = await documents.QueryRequiredAsync<FinancialTransaction>(
            SQLQueries.SELECT_ФинансоваяОперацияПоИд, new { Id = id }, cancellationToken);
        return rows.SingleOrDefault();
    }

    /// <summary>Читает конкретную операцию только при доступном представлении и текущей идентичности.</summary>
    public virtual async Task<FinancialTransaction> GetAsync(DbManager documents, DbManager users,
        string? windowsPrincipal, int id, CancellationToken cancellationToken = default)
    {
        if (id <= 0)
            throw new FormatException("Некорректный код финансовой операции.");
        var access = await AccessAsync(documents, users, windowsPrincipal, cancellationToken);
        if (!access.CanBrowse)
            throw new UnauthorizedAccessException("Нет доступа к финансовым операциям.");
        var rows = await documents.QueryRequiredAsync<FinancialTransaction>(
            SQLQueries.SELECT_ФинансоваяОперацияПоИд, new { Id = id }, cancellationToken);
        return rows.SingleOrDefault() ??
            throw new FormatException("Финансовая операция недоступна или не существует.");
    }
}
