using System.Globalization;
using System.Text.RegularExpressions;

namespace Clayzor.Lib.Entities.Documents.SZ;

/// <summary>Условия автозаполнения из действующего договора и конкретного вида документа.</summary>
public sealed record PaymentSchedule(int Receipt,int Payment,decimal? Amount,string Description)
{
    private static int Day(int code,DateOnly date)
    {
        if(code/100 is <1 or >3 || code%100 is not (>=1 and <=31 or 99))
            throw new DocumentRuleException("Проверьте код дня договора.");
        return Math.Min(code%100,DateTime.DaysInMonth(date.Year,date.Month));
    }

    /// <summary>Месяц услуги. Документ, полученный в последний день при режиме 3, относится к текущему месяцу.</summary>
    public DateOnly Month(DateOnly document)
    {
        var received=Day(Receipt,document);
        var paid=Day(Payment,document);
        var end=Receipt/100==3 && document.Day==DateTime.DaysInMonth(document.Year,document.Month);
        var offset=end?0:2-Receipt/100;
        if(!end && document.Day>received && document.Day>paid)offset++;
        return new DateOnly(document.Year,document.Month,1).AddMonths(offset);
    }

    /// <summary>Исключающая правая граница для поиска предыдущего рабочего дня.</summary>
    internal static DateOnly Limit(DateOnly service,int code)
    {
        var month=new DateOnly(service.Year,service.Month,1).AddMonths(code/100-2);
        return month.AddDays(Day(code,month)-1);
    }

    /// <summary>Срок и месяц проверяются до замещения полей. Поиск ограничен месяцем.</summary>
    public async Task<DateOnly> DueAsync(DateOnly month,DateOnly today,Choice contract,ISzDirectory directory,CancellationToken ct)
    {
        if(contract.Starts is DateTime start && month<DateOnly.FromDateTime(start) ||
            contract.Ends is DateTime end && month.AddMonths(1).AddDays(-1)>DateOnly.FromDateTime(end))
            throw new DocumentRuleException("Месяц услуги выходит за срок действия договора.");
        var day=Limit(month,Payment).AddDays(-1);
        for(var i=0;i<31;i++,day=day.AddDays(-1))
        {
            ct.ThrowIfCancellationRequested();
            var facts=await directory.Find(new("working",day),"",null,ct);
            if(facts is not [{Id:0 or 1}])throw new DocumentRuleException("Календарь не подтверждён.");
            if(facts[0].Id==1)return day<today?today:day;
        }
        throw new DocumentRuleException("Не найден рабочий день.");
    }

    /// <summary>Подставляет календарный месяц услуги и имена сторон без обработки имён как шаблонов.</summary>
    public string Describe(DateOnly month,string customer,string contractor)=>
        Regex.Replace(Description,"@(месяц|год|Заказчик|Исполнитель)",match=>match.Value.ToLowerInvariant() switch
        {
            "@месяц"=>CultureInfo.GetCultureInfo("ru-RU").DateTimeFormat.GetMonthName(month.Month),
            "@год"=>month.Year.ToString(CultureInfo.InvariantCulture),
            "@заказчик"=>customer,
            _=>contractor
        },RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
}
