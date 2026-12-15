using System.Security.Claims;
using Clayzor.Lib.DALC;
using Dapper;

namespace Clayzor.Lib.Entities.Inventory;

/// <summary>Дополнительные реквизиты существующего сотрудника.</summary>
public sealed record EmployeeFields
{
    /// <summary>Фамилия.</summary>
    public string? Surname { get; set; }
    /// <summary>Имя.</summary>
    public string? Given { get; set; }
    /// <summary>Отчество.</summary>
    public string? Patronymic { get; set; }
    /// <summary>LastName.</summary>
    public string? LastName { get; set; }
    /// <summary>FirstName.</summary>
    public string? FirstName { get; set; }
    /// <summary>MiddleName.</summary>
    public string? MiddleName { get; set; }
    /// <summary>КодЛицаЗаказчика.</summary>
    public int? OrganizationId { get; set; }
    /// <summary>Наименование заказчика из Инвентаризации.</summary>
    public string? OrganizationName { get; set; }
    /// <summary>Код автора последнего изменения.</summary>
    public int? ChangedById { get; set; }
    /// <summary>Состояние.</summary>
    public int? Status { get; set; }
    /// <summary>Login.</summary>
    public string? Login { get; set; }
    /// <summary>AccountDisabled.</summary>
    public bool? AccountDisabled { get; set; }
    /// <summary>DisplayName.</summary>
    public string? DisplayName { get; set; }
    /// <summary>ЛичнаяПапка.</summary>
    public string? Folder { get; set; }
    /// <summary>Язык.</summary>
    public string? Language { get; set; }
    /// <summary>Примечания.</summary>
    public string? Notes { get; set; }
    /// <summary>Код сотрудника.</summary>
    public int Id { get; set; }
    /// <summary>Код лица.</summary>
    public int? PersonId { get; set; }
    /// <summary>Идентификатор.</summary>
    public Guid? Guid { get; set; }
    /// <summary>Почта.</summary>
    public string? Email { get; set; }
    /// <summary>Дата изменения.</summary>
    public DateTime? ChangedAt { get; set; }
    /// <summary>Автор.</summary>
    public string? ChangedBy { get; set; }
    /// <summary>Срок действия.</summary>
    public DateTime? AccountExpires { get; set; }

    /// <summary>Группа посменной работы.</summary>
    public bool IsGroup => PersonId is null && Status == 0;

    /// <summary>Читает данные по ключу.</summary>
    public static async Task<EmployeeFields?> ReadAsync(DbManager db, int id) =>
        (await db.QueryRequiredAsync<EmployeeFields>(SQLQueries.SELECT_UserFields, new { Id = id })).SingleOrDefault();

    /// <summary>Транслитерация части имени по правилам базы.</summary>
    public static async Task<string?> TransliterateAsync(DbManager db, string word) =>
        (await db.QueryRequiredAsync<string>(SQLQueries.SELECT_UserTranslit, new { word })).SingleOrDefault();

    /// <summary>Проверяет полномочия вошедшего оператора.</summary>
    public static bool Privileged(ClaimsPrincipal user) => user.Identity?.IsAuthenticated == true &&
        (user.IsInRole(@"EURO\Domain Admins") || user.IsInRole(@"TEST\Programists"));

    internal IEnumerable<(string Column, object? Before, object? After)> Changes(EmployeeFields next)
    {
        var fields = new (string Column, object? Before, object? After)[]
        {
            ("Фамилия", Surname ?? "", next.Surname ?? ""),
            ("Имя", Given ?? "", next.Given ?? ""),
            ("Отчество", Patronymic ?? "", next.Patronymic ?? ""),
            ("LastName", LastName ?? "", next.LastName ?? ""),
            ("FirstName", FirstName ?? "", next.FirstName ?? ""),
            ("MiddleName", MiddleName ?? "", next.MiddleName ?? ""),
            ("КодЛицаЗаказчика", OrganizationId, next.OrganizationId),
            ("Состояние", Status, next.Status),
            ("Login", Login ?? "", next.Login ?? ""),
            ("AccountDisabled", AccountDisabled, next.AccountDisabled),
            ("DisplayName", DisplayName ?? "", next.DisplayName ?? ""),
            ("ЛичнаяПапка", Folder ?? "", next.Folder ?? ""),
            ("Язык", Language ?? "", next.Language ?? ""),
            ("Примечания", Notes ?? "", next.Notes ?? ""),
        };
        return fields.Where(f => !Equals(f.Before, f.After) &&
            (f.Column != "AccountDisabled" || AccountDisabled.HasValue || !string.IsNullOrEmpty(next.Login)));
    }

    /// <summary>Есть сохраняемые изменения.</summary>
    public bool Changed(EmployeeFields next) => Changes(next).Any();

    /// <summary>Ошибка обязательности английской фамилии.</summary>
    public const string MissingLastName = "Не заполнено поле \"Last Name\".";
    /// <summary>Ошибка обязательности английского имени.</summary>
    public const string MissingFirstName = "Не заполнено поле \"First Name\".";

    /// <summary>Проверка прав и обязательности английских частей имени.</summary>
    public string? Validate(EmployeeFields next, bool privileged, bool personnel)
    {
        if (next.Id != Id || Id <= 0) return "Сотрудник изменился. Обновите форму.";
        if (!privileged && (!personnel || Changes(next).Any(x => x.Column != "Состояние")))
            return personnel && Status != next.Status ? "Вы можете менять только состояние сотрудника" : "Нет прав на изменение данных";
        if (next.Status != Status && next.Status is < 0 or > 6) return "Недопустимое состояние.";
        if (next.Language != Language && next.Language is not ("ru" or "en" or "fr" or "de"))
            return "Недопустимый язык.";
        if (privileged && !(next.AccountDisabled == true && (AccountDisabled.HasValue || !string.IsNullOrEmpty(next.Login))))
        {
            if (!string.IsNullOrWhiteSpace(next.Surname) && string.IsNullOrWhiteSpace(next.LastName))
                return MissingLastName;
            if (!string.IsNullOrWhiteSpace(next.Given) && string.IsNullOrWhiteSpace(next.FirstName))
                return MissingFirstName;
        }
        return null;
    }

    /// <summary>Проверяет текущего оператора и атомарно сравнивает только изменяемые столбцы.</summary>
    public async Task<string?> ApplyAsync(DbManager db, EmployeeFields next, ClaimsPrincipal user, int operatorId)
    {
        var actor = await Employee.GetCurrentWithRolesAsync(db, user.Identity?.Name);
        if (actor is null || actor.Id != operatorId) return "Не удалось подтвердить сотрудника.";
        var error = Validate(next, Privileged(user), actor.HasRole(Роли.Кадровик));
        if (error != null || !Changed(next)) return error;

        var parameters = new DynamicParameters(new { Id });
        var updates = new List<string>();
        var checks = new List<string>();
        foreach (var (column, before, after) in Changes(next))
        {
            var index = updates.Count;
            parameters.Add($"v{index}", after);
            updates.Add($"[{column}]=@v{index}");
            if (before is null)
                checks.Add($"[{column}] IS NULL");
            else
            {
                parameters.Add($"old{index}", before);
                checks.Add(before is string
                    ? $"CONVERT(varbinary(max),ISNULL(CONVERT(nvarchar(max),[{column}]),N''))=CONVERT(varbinary(max),@old{index})"
                    : $"[{column}]=@old{index}");
            }
        }
        var sql = string.Format(SQLQueries.UPDATE_UserFields, string.Join(",", updates), string.Join(" AND ", checks));
        return await db.ExecuteWriteScalarAsync<int>(sql, parameters) == 1
            ? null : "Сотрудник удалён или это поле уже изменено. Обновите данные перед сохранением.";
    }
}

/// <summary>Реквизиты досье физического лица для сверки.</summary>
public sealed class EmployeePassport
{
    /// <summary>Фамилия.</summary>
    public string? Surname { get; set; }
    /// <summary>Имя.</summary>
    public string? Given { get; set; }
    /// <summary>Отчество.</summary>
    public string? Patronymic { get; set; }
    /// <summary>LastName.</summary>
    public string? LastName { get; set; }
    /// <summary>FirstName.</summary>
    public string? FirstName { get; set; }
    /// <summary>MiddleName.</summary>
    public string? MiddleName { get; set; }
    /// <summary>Код страны.</summary>
    public int? CountryId { get; set; }
    /// <summary>Страна.</summary>
    public string? Country { get; set; }
    /// <summary>ИНН.</summary>
    public string? TaxId { get; set; }
    /// <summary>Формат регистрации.</summary>
    public bool ShowTax { get; set; }
    /// <summary>Действующие реквизиты.</summary>
    public int? CardId { get; set; }
    /// <summary>Дата рождения.</summary>
    public DateTime? BirthDate { get; set; }

    /// <summary>Получает реквизиты из DS_doc и локализованное название территории из DS_user.</summary>
    public static async Task<EmployeePassport?> ReadAsync(DbManager db, DbManager documents, int personId, string? language)
    {
        var row = (await documents.QueryRequiredAsync<EmployeePassport>(SQLQueries.SELECT_UserPassport,
            new { PersonId = personId })).SingleOrDefault();
        if (row?.CountryId != null)
            row.Country = (await db.QueryRequiredAsync<string>(SQLQueries.SELECT_UserCountry,
                new { Id = row.CountryId, Language = language })).SingleOrDefault();
        return row;
    }
}
