using Clayzor.Lib.DALC;
using Dapper;
using System.Data;

namespace Clayzor.Lib.Entities.Inventory;

/// <summary>Замещение сотрудника с календарными датами и исключительной верхней границей периода.</summary>
public sealed record EmployeeReplacement
{
    /// <summary>Код замещения.</summary>
    public int Id { get; set; }
    /// <summary>Код замещаемого.</summary>
    public int EmployeeId { get; set; }
    /// <summary>Замещаемый сотрудник.</summary>
    public string? EmployeeName { get; set; }
    /// <summary>Лицо для подбора основания.</summary>
    public int? PersonId { get; set; }
    /// <summary>Первый день отсутствия.</summary>
    public DateTime? StartDate { get; set; }
    /// <summary>День выхода на работу.</summary>
    public DateTime? ReturnDate { get; set; }
    /// <summary>Исполняющий обязанности.</summary>
    public int? DeputyId { get; set; }
    /// <summary>Документ-основание.</summary>
    public int? DocumentId { get; set; }
    /// <summary>Примечание.</summary>
    public string? Notes { get; set; }
    /// <summary>Момент изменения записи.</summary>
    public DateTime? ChangedAt { get; set; }
    /// <summary>Код изменившего сотрудника.</summary>
    public int? ChangedBy { get; set; }
    /// <summary>Автор изменения.</summary>
    public string? Editor { get; set; }

    /// <summary>Проверяет поля в порядке V4 и указывает, куда вернуть фокус.</summary>
    public (string Field, string Message)? Validate()
    {
        if (StartDate == null) return (nameof(StartDate), "Не указан первый день отсутствия сотрудника!");
        if (ReturnDate == null) return (nameof(ReturnDate), "Не указан день выхода сотрудника на работу!");
        if (DeputyId is not > 0) return (nameof(DeputyId), "Не указан исполняющий обязанности!");
        if (DocumentId is not > 0) return (nameof(DocumentId), "Не указан документ-основание!");
        if (string.IsNullOrWhiteSpace(Notes)) return (nameof(Notes), "Уточните основание замещения(заполните поле Примечание)!");
        if (EmployeeId == DeputyId) return (nameof(DeputyId), "Сотрудник не может замещать сам себя!");
        if ((ReturnDate.Value.Date - StartDate.Value.Date).Days is < 1 or > 30)
            return (nameof(ReturnDate), "Время замещения должно быть в диапазоне от 1 до 30 дней.");
        if (Notes.Length > 300) return (nameof(Notes), "Примечание не должно превышать 300 символов.");
        return null;
    }

    /// <summary>Для новой записи обязателен код сотрудника, для существующей — совпадение владельца и доступ SQL principal.</summary>
    public static Task<EmployeeReplacement?> ReadAsync(DbManager db, int id, int? employeeId, CancellationToken ct = default) =>
        ReadAsync(db, id, employeeId, null, null, ct);

    /// <summary>Дополнительно сверяет подтверждённого сотрудника и Windows principal с доступом к замещаемому.</summary>
    public static async Task<EmployeeReplacement?> ReadAsync(DbManager db, int id, int? employeeId,
        int? actorId, string? login, CancellationToken ct = default)
    {
        if (id < 0 || employeeId is <= 0 || id == 0 && employeeId == null ||
            actorId is <= 0 || actorId.HasValue && string.IsNullOrWhiteSpace(login)) return null;
        return (await db.QueryRequiredAsync<EmployeeReplacement>(SQLQueries.SELECT_EmployeeReplacement,
            new { Id = id, EmployeeId = employeeId, ActorId = actorId, Login = login }, ct)).SingleOrDefault();
    }

    /// <summary>Изменяет только запись текущего владельца после повторной проверки полномочий и версии.</summary>
    public async Task<(string Field, string Message)?> SaveAsync(DbManager db, DbManager documents,
        string? login, int actorId, bool delete = false)
    {
        if (EmployeeId <= 0 || Id < 0 || delete && Id == 0 || Id > 0 && ChangedAt == null)
            return ("", "Замещение недоступно.");
        if (!delete && Validate() is { } invalid) return invalid;
        var actor = await Employee.GetCurrentAsync(db, login);
        if (actor == null || actor.Id != actorId) return ("", "Не удалось подтвердить сотрудника.");
        if (!delete && !(await documents.QueryRequiredAsync<int>(SQLQueries.SELECT_ReplacementDocument,
            new { DocumentId, PersonId })).Any())
            return (nameof(DocumentId), "Документ недоступен или не относится к замещаемому сотруднику.");

        var parameters = new DynamicParameters(new { Id, EmployeeId, PersonId, ChangedAt, ActorId = actorId, Login = login });
        if (!delete)
        {
            parameters.Add("StartDate", StartDate!.Value.Date, DbType.Date);
            parameters.Add("ReturnDate", ReturnDate!.Value.Date, DbType.Date);
            parameters.Add("DeputyId", DeputyId);
            parameters.Add("DocumentId", DocumentId);
            parameters.Add("Notes", Notes, DbType.AnsiString, size: 300);
        }
        var sql = delete ? SQLQueries.DELETE_EmployeeReplacement :
            Id == 0 ? SQLQueries.INSERT_EmployeeReplacement : SQLQueries.UPDATE_EmployeeReplacement;
        var result = await db.ExecuteWriteScalarAsync<int>(sql, parameters);
        if (!delete && Id == 0 && result > 0)
        {
            Id = result;
            return null;
        }
        return result == 1 ? null : ("", "Замещение уже изменено или удалено. Обновите форму.");
    }
}
