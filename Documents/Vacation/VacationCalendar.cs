using System.Globalization;
using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Entities.Documents.Vacation;

/// <summary>Откуда пришло изменение. Последняя введённая граница не подменяется ранее рассчитанной.</summary>
public enum PeriodChange
{
    /// <summary>Ввод начала.</summary>
    First,
    /// <summary>Ввод количества дней.</summary>
    Days,
    /// <summary>Ввод или явная очистка конца.</summary>
    Last,
    /// <summary>Изменился регион.</summary>
    Company,
    /// <summary>Сохранённое значение: вычисляется только выход.</summary>
    Open
}

/// <summary>Источник корпоративного календаря.</summary>
public interface IVacationCalendar
{
    /// <summary>Праздничные даты территории и предков на полуинтервале.</summary>
    Task<IReadOnlyList<DateOnly>> HolidaysAsync(int region,DateOnly first,DateOnly until,CancellationToken ct);
    /// <summary>Первый рабочий день не раньше указанного.</summary>
    Task<DateOnly> WorkdayAsync(int region,DateOnly from,CancellationToken ct);
}

/// <summary>Результат единого пересчёта.</summary>
public sealed record VacationPeriod(VacationBody Body,DateOnly? ReturnDay)
{
    /// <summary>Границы хранимой даты smalldatetime.</summary>
    public static bool Storable(DateOnly date) => date>=new DateOnly(1900,1,1) && date<=new DateOnly(2079,6,6);

    /// <summary>Только целое значение. Пустая строка обрабатывается контролом как очистка.</summary>
    public static bool TryDays(string text,out int days) =>
        int.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out days) && days is >=1 and <=1095;

    /// <summary>Сохраняет обе ручные границы либо ищет минимальный конец по числу дней.</summary>
    public static async Task<VacationPeriod> CalculateAsync(IVacationCalendar calendar,int region,
        VacationBody value,PeriodChange change,CancellationToken ct)
    {
        if (value.First is { } start && !Storable(start) || value.Last is { } end && !Storable(end))
            throw new DocumentRuleException("Дата не помещается в хранимый диапазон.");
        if (change==PeriodChange.Open)
            return new(value,value.Last is { } last ? await calendar.WorkdayAsync(region,last.AddDays(1),ct) : null);

        if (change==PeriodChange.Last && value.Last==null)
            return new(value with { Days=null },null);
        if (change==PeriodChange.First && value.First==null || change==PeriodChange.Days && value.Days==null)
            return new(value with { Last=null },null);

        if (change==PeriodChange.Last && value.First>value.Last)
            value=value with { First=value.Last };
        if (change==PeriodChange.First && value.First>value.Last && value.Days==null)
            value=value with { Last=value.First };

        if (value.First is not { } first) return new(value,null);
        var calculateLast=change==PeriodChange.Days || change==PeriodChange.First && value.Days.HasValue ||
            change==PeriodChange.Company && value.Last==null && value.Days.HasValue;
        if (calculateLast)
        {
            if (value.Days is not (>=1 and <=1095))
                throw new DocumentRuleException("Укажите от 1 до 1095 дней.");
            var remaining=value.Days.Value;
            var day=first;
            // Запрос ограничен диапазоном хранения и четырьмя годами, а не числом обращений на каждый день.
            var limit=DateOnly.FromDayNumber(Math.Min(new DateOnly(2079,6,7).DayNumber,first.DayNumber+1464));
            var dates=(await calendar.HolidaysAsync(region,day,limit,ct)).ToHashSet();
            while (day<limit && (dates.Contains(day) || --remaining>0)) day=day.AddDays(1);
            if (day>=limit) throw new DocumentRuleException("Не удалось определить последний день отпуска в допустимом диапазоне.");
            value=value with { Last=day };
        }
        else if (value.Last is { } through)
        {
            if (through<first) throw new DocumentRuleException("Дата конца отпуска должна быть не меньше даты начала отпуска.");
            var holidays=await calendar.HolidaysAsync(region,first,through.AddDays(1),ct);
            var days=through.DayNumber-first.DayNumber+1-holidays.Where(x=>x>=first && x<=through).Distinct().Count();
            value=value with { Days=days };
        }
        ct.ThrowIfCancellationRequested();
        if (value.Last==null || value.Days is not (>=1 and <=1095)) return new(value,null);
        return new(value,await calendar.WorkdayAsync(region,value.Last.Value.AddDays(1),ct));
    }
}

/// <summary>Строгое чтение дат из Инвентаризации. Ошибка календаря не заменяется пустой выборкой.</summary>
public sealed class SqlVacationCalendar(DbManager users) : IVacationCalendar
{
    /// <inheritdoc/>
    public async Task<IReadOnlyList<DateOnly>> HolidaysAsync(int region,DateOnly first,DateOnly until,CancellationToken ct)
    {
        var days=await users.QueryRequiredAsync<DateTime>(SQLQueries.VacationHolidays,
            new { Region=region,First=first.ToDateTime(TimeOnly.MinValue),Until=until.ToDateTime(TimeOnly.MinValue) },ct);
        return days.Select(DateOnly.FromDateTime).ToArray();
    }

    /// <inheritdoc/>
    public async Task<DateOnly> WorkdayAsync(int region,DateOnly from,CancellationToken ct)
    {
        var date=(await users.QueryRequiredAsync<DateTime?>(SQLQueries.VacationWorkday,
            new { Region=region, First=from.ToDateTime(TimeOnly.MinValue) },ct)).SingleOrDefault();
        return date.HasValue && DateOnly.FromDateTime(date.Value)>=from ? DateOnly.FromDateTime(date.Value) :
            throw new DocumentRuleException("Календарь не подтвердил день выхода.");
    }
}
