using System.Globalization;
using System.Text;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;

namespace Clayzor.Lib.Entities.Transactions;

/// <summary>Разрешённый тип выписки.</summary>
public sealed record ExtractionTypeInfo
{
    /// <summary>Код типа отчёта.</summary>
    public int Id { get; init; }
    /// <summary>Название типа отчёта.</summary>
    public string Name { get; init; } = "";
}

/// <summary>Компания-распорядитель для выписки.</summary>
public sealed record ExtractionCompanyInfo
{
    /// <summary>Код лица.</summary>
    public int Id { get; init; }
    /// <summary>Название компании.</summary>
    public string Name { get; init; } = "";
}

/// <summary>Набор параметров внешней выписки.</summary>
public sealed record ExtractionRequest
{
    /// <summary>Выбранный доступный тип.</summary>
    public int TypeReport { get; init; }
    /// <summary>Дата выписки; NULL заменяется текущим днём.</summary>
    public DateTime? Date { get; init; }
    /// <summary>Коды проектов без дублей.</summary>
    public IReadOnlyList<int> Projects { get; init; } = [];
    /// <summary>Коды компаний без дублей.</summary>
    public IReadOnlyList<int> Companies { get; init; } = [];
    /// <summary>Детализация: 2 — обычная, 1 — по компаниям, 0 — без детализации.</summary>
    public int Detail { get; init; }

    /// <summary>Формирует совместимый URL отчёта без выполнения внешнего действия.</summary>
    public string BuildReportUrl(string baseAddress, DateTime now)
    {
        if (TypeReport <= 0 || Detail is < 0 or > 2)
            throw new FormatException("Недопустимые параметры выписки.");
        if (Projects.Any(x => x <= 0) || Companies.Any(x => x <= 0))
            throw new FormatException("Недопустимый код в списке выписки.");
        var builder = new StringBuilder(Append(baseAddress, "TypeReport", TypeReport));
        Append(builder, "Date", (Date ?? now).ToString("dd.MM.yyyy", CultureInfo.InvariantCulture));
        Append(builder, "BProjects", string.Join(',', Projects.Distinct()));
        Append(builder, "Persons", string.Join(',', Companies.Distinct()));
        if (Detail == 2) Append(builder, "BreakByCompany", 1);
        Append(builder, "Detail", Detail);
        Append(builder, "DT", now.Ticks);
        return builder.ToString();
    }

    /// <summary>Формирует адрес порядка выписки с учётом существующего query.</summary>
    public static string BuildOrderUrl(string baseAddress, int typeReport)
    {
        if (typeReport <= 0) throw new FormatException("Не выбран тип выписки.");
        return Append(baseAddress, "typeReport", typeReport);
    }

    private static string Append(string address, string key, object value)
    {
        if (string.IsNullOrWhiteSpace(address)) throw new FormatException("Не настроен адрес отчёта.");
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw new FormatException("Недопустимый адрес отчёта.");
        return address + (uri.Query.Length == 0 ? "?" : "&") + key + "=" +
            Uri.EscapeDataString(Convert.ToString(value, CultureInfo.InvariantCulture) ?? "");
    }

    private static void Append(StringBuilder builder, string key, object value) =>
        builder.Append('&').Append(key).Append('=').Append(Uri.EscapeDataString(
            Convert.ToString(value, CultureInfo.InvariantCulture) ?? ""));
}

/// <summary>Права и справочники выписки.</summary>
public static class ExtractionDirectory
{
    /// <summary>Возвращает только типы, разрешённые свежими effective roles текущего сотрудника.</summary>
    public static async Task<ExtractionTypeInfo[]> ReadTypesAsync(DbManager persons, DbManager users,
        string? windowsPrincipal, CancellationToken cancellationToken = default)
    {
        var roles = await Employee.GetCurrentRoleIdsAsync(users, windowsPrincipal, cancellationToken);
        if (roles.Count == 0) return [];
        var rows = await persons.QueryRequiredAsync<ExtractionTypeInfo>(SQLQueries.SELECT_ТипыВыписки,
            new { Roles = roles.ToArray() }, cancellationToken);
        return rows.ToArray();
    }

    /// <summary>Читает уникальных распорядителей для списка компаний.</summary>
    public static async Task<ExtractionCompanyInfo[]> ReadCompaniesAsync(DbManager persons,
        CancellationToken cancellationToken = default)
    {
        var rows = await persons.QueryRequiredAsync<ExtractionCompanyInfo>(SQLQueries.SELECT_КомпанииВыписки,
            null, cancellationToken);
        return rows.ToArray();
    }
}
