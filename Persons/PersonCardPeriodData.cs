using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Результат диалога с включительными датами и без смещения часового пояса.</summary>
public sealed record PersonCardPeriodChoice(int PersonId, DateTime? From, DateTime? To);

/// <summary>Строка исходного запроса с исключительной датой До.</summary>
public sealed class PersonCardPeriodRow
{
    /// <summary>Код лица.</summary>
    public int PersonId { get; set; }
    /// <summary>1, если итоговый интервал непустой.</summary>
    public int Valid { get; set; }
    /// <summary>Начало свободного интервала.</summary>
    public DateTime? From { get; set; }
    /// <summary>Исключительное окончание свободного интервала.</summary>
    public DateTime? To { get; set; }
}

/// <summary>Читает свободный диапазон карточек без записи и преобразует границы один раз.</summary>
public static class PersonCardPeriodData
{
    /// <summary>Проверяет доступ и вычисляет ближайший свободный диапазон через legacy-алгоритм.</summary>
    public static async Task<PersonCardPeriodRow?> CheckAsync(DbManager db, int personId,
        DateTime? from, DateTime? to, CancellationToken cancellationToken = default)
    {
        if (personId <= 0) return null;
        var openStart = new DateTime(1980, 1, 1);
        var openEnd = new DateTime(2050, 1, 1);
        if (from is { } start && (start.Date < openStart || start.Date >= openEnd) ||
            to is { } end && (end.Date < openStart || end.Date > openEnd) ||
            from.HasValue && to.HasValue && from.Value.Date > to.Value.Date) return null;
        var access = await PersonAccessData.ReadSnapshotAsync(db, personId, cancellationToken);
        if (access is null || access.Level == PersonAccessLevel.None) return null;
        DateTime? exclusiveTo = !to.HasValue || to.Value.Date >= openEnd ? null : to.Value.Date.AddDays(1);
        var rows = await db.QueryRequiredAsync<PersonCardPeriodRow>(SQLQueries.SELECT_PersonCardFreePeriod,
            new { PersonId = personId, From = from?.Date, To = exclusiveTo }, cancellationToken);
        return rows.SingleOrDefault();
    }

    /// <summary>Возвращает PersonID/From/To; 1980/2050 становятся открытыми, До вычитается один день.</summary>
    public static PersonCardPeriodChoice? ToChoice(PersonCardPeriodRow? row, DateTime? requestedTo = null)
    {
        if (row is null || row.Valid != 1 || row.From is not { } from || row.To is not { } to ||
            from >= new DateTime(2050, 1, 1) || from >= to) return null;
        var openEnd = new DateTime(2050, 1, 1);
        var lastClosedDay = openEnd.AddDays(-1);
        DateTime? inclusiveTo;
        if (to == openEnd)
            inclusiveTo = requestedTo?.Date == lastClosedDay
                ? DateTime.SpecifyKind(lastClosedDay, DateTimeKind.Unspecified)
                : null;
        else
            inclusiveTo = DateTime.SpecifyKind(to.Date.AddDays(-1), DateTimeKind.Unspecified);
        return new(row.PersonId,
            from == new DateTime(1980, 1, 1) ? null : DateTime.SpecifyKind(from.Date, DateTimeKind.Unspecified),
            inclusiveTo);
    }
}
