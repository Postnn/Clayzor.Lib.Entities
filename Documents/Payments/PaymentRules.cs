using Clayzor.Lib.Entities.Documents.SZ;

namespace Clayzor.Lib.Entities.Documents.Payments;

/// <summary>Проверки, общие для ввода, записи и подписания платёжной ЭФ.</summary>
public static class PaymentRules
{
    /// <summary>Дата расчёта без подстановки второй даты в ордер.</summary>
    public static DateOnly Day(Payment value,DateOnly header) => (value as DatedPayment)?.Paid??header;

    /// <summary>Дата ставки ограничена только расчётными основаниями данной формы.</summary>
    public static async Task<DateOnly> VatDay<T>(DocumentContent<T> input,Func<DocumentLink,Task<DateOnly>> read) where T:Payment
    {
        var date=input.Header.Date;
        var paid=input.Body is DatedPayment p?p.Paid??DateOnly.FromDateTime(DateTime.Today):date;
        if(paid>date)date=paid;
        foreach(var link in input.Links.DeclaredBases.Where(x=>x.FieldId is 494 or 673 or 1623 or 1626 or 1627 or 1628 or 1629 or 1630))
        {
            var day=await read(link);
            if(day<date)date=day;
        }
        return date;
    }

    /// <summary>При ручном изменении второй суммы сохраняется выбор до выравнивания.</summary>
    public static SwiftTransfer Credit(SwiftTransfer swift,decimal? value)
    {
        var credit=value??swift.Amount;
        return swift with { Credit=credit,LossBearer=credit==swift.Amount?null:swift.LossBearer };
    }

    /// <summary>Сумма списания обновляет поступление только при совпадении прежних величин.</summary>
    public static T Debit<T>(T payment,decimal? value) where T:Payment
    {
        if(payment is not SwiftTransfer swift)return payment with {Amount=value};
        return (T)(Payment)Credit(swift with {Amount=value},swift.Credit==swift.Amount?value:swift.Credit);
    }

    /// <summary>У объединённой ставки одно округление после суммирования брутто.</summary>
    public static Allocation MergeVat(Allocation current,decimal gross,decimal? fraction)
    {
        var amount=current.Amount+gross;
        return new(current.Item,amount,SzRules.Included(amount,fraction)??0);
    }

    /// <summary>Единый итог по принятым позициям. Существующий бюджет не уменьшается автоматически.</summary>
    public static DocumentContent<T> Distribute<T>(DocumentContent<T> input,DocumentSection<Allocation> lines) where T:Payment
    {
        var next=input with {Sections=input.Sections.With(lines)};
        if(lines.Key!="vat")return next;
        var amount=lines.Rows.Sum(x=>x.Data.Amount);
        var body=amount>0?Debit(input.Body,amount):input.Body;
        return next with { Body=body with {VatCode=lines.Rows.Length==1?lines.Rows[0].Data.Item:null,
            Tax=lines.Rows.IsEmpty?null:lines.Rows.Sum(x=>x.Data.Tax??0)} };
    }

    // Процедура валидирует весь переданный вектор, даже если изменён один видимый реквизит.
    internal static IEnumerable<DocumentIssue> CheckChanges<T>(DocumentSnapshot<T> source,DocumentContent<T> input) where T:Payment
    {
        if(!source.HasForm || input.Header==source.Content.Header && input.Body==source.Content.Body)yield break;
        var declared=source.Type.Fields.Select(x=>x.Column).ToHashSet(StringComparer.Ordinal);
        foreach(var name in DocumentValues.Names)
        {
            if(declared.Contains(name) || source.Values[name] is null ||
               source.Values[name] is string text && text.TrimEnd(' ').Length==0)continue;
            yield return new("archive","В архивной ЭФ заполнены поля вне действующей карты. Изменение шапки и реквизитов недоступно. Исходные данные сохранены.");
            yield break;
        }
    }

    /// <summary>Проверка содержимого без обращения к внешним источникам.</summary>
    public static IEnumerable<DocumentIssue> Check<T>(DocumentContent<T> input) where T:Payment
    {
        var m=input.Body;
        if(m.Payer is not >0 || m.Recipient is not >0 || m.Currency is not >0 ||
           string.IsNullOrWhiteSpace(m.PayerName) || string.IsNullOrWhiteSpace(m.RecipientName))
            yield return new("Payer","Выберите стороны, наименования и валюту платежа.");
        if(m.Amount is not >0 || decimal.Round(m.Amount.Value,2)!=m.Amount)
            yield return new("Amount","Введите положительную сумму с точностью до сотых.");
        if(m.Rate is not >0) yield return new("Rate","Введите положительный курс.");
        if(string.IsNullOrWhiteSpace(m.Purpose)) yield return new("Purpose","Заполните назначение платежа.");
        else if(m is DatedPayment && m.Purpose.Length>210)
            yield return new("Purpose","Назначение длиннее 210 символов. Проверьте его перед выгрузкой.",false,false);
        if(m is DatedPayment dated)
        {
            if(dated.Paid==null)yield return new("Paid","Укажите дату оплаты.");
            if(dated.Received==null)yield return new("Received","Укажите дату поступления.");
        }
        if(m is PaymentOrder order)
        {
            if(m.Currency!=183)yield return new("Currency","Поручение оформляется в рублях.");
            if(order.WithoutAccount==true ? m.PayerAccount!=null :
                m.PayerAccount is not >0 || Missing(m.PayerNumber,order.PayerBic,order.PayerClearing,order.PayerBankName))
                yield return new("PayerAccount","Проверьте счёт и банковские реквизиты плательщика.");
            if(m.RecipientAccount is not >0 || Missing(m.RecipientNumber,order.RecipientBic,order.RecipientClearing,order.RecipientBankName))
                yield return new("RecipientAccount","Проверьте счёт и банковские реквизиты получателя.");
        }
        if(m is SwiftTransfer swift)
        {
            if(swift.Credit is not >0 || decimal.Round(swift.Credit.Value,2)!=swift.Credit)
                yield return new("Credit","Проверьте сумму поступления.");
            if(swift.Credit!=m.Amount ? swift.LossBearer is not (1 or 2) : swift.LossBearer!=null)
                yield return new("LossBearer","Проверьте плательщика потерь.");
            if(swift.Received<swift.Paid)yield return new("Received","Поступление раньше оплаты.");
            if(Missing(swift.PayerNumber))yield return new("PayerNumber","Введите счёт плательщика.");
        }
        if(m is MemorialOrder && m.PayerAccount is not >0 && m.RecipientAccount is not >0)
            yield return new("PayerAccount","Укажите хотя бы один счёт.");
        foreach(var section in input.Sections.Items)
        {
            var rows=input.Sections.Get<Allocation>(section.Key).Rows;
            if(rows.IsEmpty && section.Key=="vat")yield return new("vat","Добавьте позицию НДС.");
            if(!rows.IsEmpty && rows.Sum(x=>x.Data.Amount)!=m.Amount)
                yield return new(section.Key,"Сумма позиций не совпадает с суммой списания.");
            if(rows.DistinctBy(x=>x.Data.Item).Count()!=rows.Length)
                yield return new(section.Key,"Повтор ставки или статьи в распределении.");
            if(section.Key=="vat" && (rows.Any(x=>x.Data.Tax==null) || (m.Tax??0)!=rows.Sum(x=>x.Data.Tax??0)))
                yield return new("vat","Проверьте итог НДС.");
        }
    }

    private static bool Missing(params string[] values)=>values.Any(string.IsNullOrWhiteSpace);
}
