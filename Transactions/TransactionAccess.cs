using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;

namespace Clayzor.Lib.Entities.Transactions;

/// <summary>Разрешения на чтение, изменение и проектные данные финансовой операции.</summary>
public sealed record TransactionAccess
{
    private static readonly Роли[] FinancialRoles =
    [
        Роли.Аудитор_реализации, Роли.Финансист_реализации,
        Роли.Аудитор_платежей, Роли.Финансист_платежей,
        Роли.Аудитор_кассы, Роли.Финансист_кассы
    ];

    /// <summary>Чтение рабочего представления.</summary>
    public bool CanBrowse { get; init; }
    /// <summary>Создание вручную хотя бы в одной разрешённой группе.</summary>
    public bool CanCreate { get; init; }
    /// <summary>Изменение существующей записи в разрешённой группе.</summary>
    public bool CanEdit { get; init; }
    /// <summary>Удаление существующей записи в разрешённой группе.</summary>
    public bool CanDelete { get; init; }
    /// <summary>Просмотр и настройка проектов.</summary>
    public bool CanUseProjects { get; init; }
    /// <summary>Запись платежей группы 1.</summary>
    public bool WritePayments { get; init; }
    /// <summary>Запись реализаций группы 2.</summary>
    public bool WriteRealization { get; init; }
    /// <summary>Запись кассовых операций группы 3.</summary>
    public bool WriteCash { get; init; }

    /// <summary>Определяет наличие одной из финансовых ролей без привязки к правам отчётов.</summary>
    public static bool HasFinancialRole(Employee? employee) => employee is not null && FinancialRoles.Any(role => employee.HasRole(role));

    /// <summary>Проверяет фактическую предметную область конкретного типа.</summary>
    public bool CanWriteGroup(int? group) => group switch
    {
        1 => WritePayments,
        2 => WriteRealization,
        3 => WriteCash,
        _ => false
    };

    /// <summary>Проверяет глобальную роль либо её назначение хотя бы одной из исходных или новых сторон.</summary>
    public bool CanWriteGroup(Employee currentUser, int? group, FinancialTransaction? original,
        FinancialTransaction? target)
    {
        var role = group switch
        {
            1 => Роли.Финансист_платежей,
            2 => Роли.Финансист_реализации,
            3 => Роли.Финансист_кассы,
            _ => (Роли)0
        };
        if (group is not (1 or 2 or 3)) return false;
        if (currentUser.HasRole(role, EmployeeRoleScope.Global)) return true;
        return (original is null || InScope(original)) && InScope(target);

        bool InScope(FinancialTransaction? row) => row is not null &&
            new[] { row.PersonBeforeId, row.PersonAfterId }.Where(x => x is > 0).Select(x => x!.Value).Distinct()
                .Any(personId => currentUser.HasRole(role, EmployeeRoleScope.PersonOnly, personId));
    }

    /// <summary>Формирует права из свежего Employee и фактических разрешений представления.</summary>
    public static async Task<TransactionAccess> ReadAsync(DbManager documents, Employee currentUser, CancellationToken cancellationToken)
    {
        if (currentUser.Id <= 0) throw new UnauthorizedAccessException("Не удалось определить сотрудника.");
        var financial = HasFinancialRole(currentUser);
        var payments = currentUser.HasRole(Роли.Финансист_платежей);
        var realization = currentUser.HasRole(Роли.Финансист_реализации);
        var cash = currentUser.HasRole(Роли.Финансист_кассы);
        var writer = payments || realization || cash;
        var grants = await TablePermissions.ReadAsync(documents, "dbo.vwТранзакции", cancellationToken);
        return new()
        {
            CanBrowse = grants.CanBrowse,
            CanCreate = writer && grants.CanBrowse && grants.CanInsert,
            CanEdit = writer && grants.CanBrowse && grants.CanUpdate,
            CanDelete = writer && grants.CanBrowse && grants.CanDelete,
            CanUseProjects = financial,
            WritePayments = payments,
            WriteRealization = realization,
            WriteCash = cash
        };
    }
}
