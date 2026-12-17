using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;

namespace Clayzor.Lib.Entities.Resources;

/// <summary>Эффективное право сотрудника. Унаследованное разрешение не является прямой записью.</summary>
public sealed record ResourceGrant(int EmployeeId, string Name, bool Admin, bool Inherited,
    string? Editor = null, DateTime? Edited = null);

/// <summary>Права для отображения в окне. При записи команда заново проверяет своё разрешение.</summary>
public sealed record ResourceAccess(bool MenuAccess, bool Editable, bool Adminable, bool CanExport,
    IReadOnlyList<ResourceGrant> Grants)
{
    private sealed class GrantRow
    {
        public int КодСотрудника { get; set; }
        public string? Сотрудник { get; set; }
        public string? ФИО { get; set; }
        public byte? МожетДаватьПрава { get; set; }
        public int? Наследуется { get; set; }
        public string? ФИОИзменил { get; set; }
        public DateTime? Изменено { get; set; }
    }

    /// <summary>Роли бухгалтерского экспорта применяются в любой области, независимо от прав редактирования.</summary>
    public static bool HasAccountingRole(Employee employee) =>
        employee.HasRole(Роли.Учётчик_ресторана) || employee.HasRole(Роли.Бухгалтер) ||
        employee.HasRole(Роли.Главный_бухгалтер_1С);

    /// <summary>Читает условия меню, представление редактирования и список прав из штатных источников.</summary>
    public static async Task<ResourceAccess?> ReadAsync(DbManager resources, DbManager persons, Employee employee,
        int id, CancellationToken token)
    {
        if (employee.Id <= 0 || id <= 0) return null;
        var edit = (await resources.QueryRequiredAsync<int>(SQLQueries.SELECT_ResourceEditAccess,
            new { Id = id }, token)).ToArray();
        if (edit.Length != 1) return null;
        var menu = (await persons.QueryRequiredAsync<int>(SQLQueries.SELECT_ResourceMenuAccess,
            new { Id = id, Actor = employee.Id }, token)).Any(x => x == 1);
        var grants = await ReadGrantsAsync(resources, id, token);
        return new(menu, edit[0] == 1, grants.Any(x => x.EmployeeId == employee.Id && x.Admin),
            HasAccountingRole(employee), grants);
    }

    internal static async Task<ResourceGrant[]> ReadGrantsAsync(DbManager resources, int id, CancellationToken token)
    {
        var rows = await resources.QueryRequiredStoredProcAsync<GrantRow>(SQLQueries.SP_ResourceRights,
            new { КодРесурса = id }, token);
        return rows.Where(x => x.КодСотрудника > 0)
            .GroupBy(x => x.КодСотрудника)
            .Select(group => group.OrderByDescending(x => x.МожетДаватьПрава == 1)
                                  .ThenByDescending(x => x.Наследуется == 0)
                                  .ThenByDescending(x => x.Изменено).ThenBy(x => x.ФИОИзменил).First())
            .Select(x => new ResourceGrant(x.КодСотрудника, x.Сотрудник ?? x.ФИО ?? $"#{x.КодСотрудника}",
                x.МожетДаватьПрава == 1, x.Наследуется != 0, x.ФИОИзменил, x.Изменено))
            .OrderBy(x => x.Name).ThenBy(x => x.EmployeeId).ToArray();
    }
}
