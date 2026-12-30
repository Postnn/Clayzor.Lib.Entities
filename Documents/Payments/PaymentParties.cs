using Clayzor.Lib.Entities.Documents.SZ;

namespace Clayzor.Lib.Entities.Documents.Payments;

/// <summary>Заполнение снимка по явному выбору. Открытие архива не перечитывает текст платежа из справочника.</summary>
public static class PaymentParties
{
    /// <summary>Обмен меняет обе стороны, их счета, печатные снимки и представительство одной операцией.</summary>
    public static Payment Swap(Payment m,int? recipientBank)
    {
        if(m is PaymentOrder {WithoutAccount:true})throw new DocumentRuleException("Сначала отключите оплату без счёта.");
        var result=m with
        {
            Payer=m.Recipient,Recipient=m.Payer,PayerFor=m.RecipientFor,RecipientFor=m.PayerFor,
            PayerName=m.RecipientName,RecipientName=m.PayerName,PayerInn=m.RecipientInn,RecipientInn=m.PayerInn,
            PayerAccount=m.RecipientAccount,RecipientAccount=m.PayerAccount,
            PayerNumber=m.RecipientNumber,RecipientNumber=m.PayerNumber
        };
        if(result is DatedPayment dated)result=dated with {PayerBank=recipientBank};
        return result is PaymentOrder o?o with
        {
            PayerKpp=o.RecipientKpp,RecipientKpp=o.PayerKpp,PayerBic=o.RecipientBic,RecipientBic=o.PayerBic,
            PayerBankName=o.RecipientBankName,RecipientBankName=o.PayerBankName,
            PayerBranch=o.RecipientBranch,RecipientBranch=o.PayerBranch,
            PayerClearing=o.RecipientClearing,RecipientClearing=o.PayerClearing
        }:result;
    }

    /// <summary>На смене даты заменяются только значения, ещё совпадающие с прежней карточкой.</summary>
    public static Payment Refresh(Payment value,bool payer,Choice before,Choice after)
    {
        if(before.Id!=after.Id || before.Id!=(payer?value.Payer:value.Recipient))throw new DocumentConflictException();
        static string Replace(string current,string? old,string? next)=>current==(old??"")?next??"":current;
        string Name(Choice x)=>value is SwiftTransfer && !string.IsNullOrWhiteSpace(x.Latin)?x.Latin:x.Name??"";
        var changed=payer?value with {PayerName=Replace(value.PayerName,Name(before),Name(after)),
            PayerInn=Replace(value.PayerInn,before.Inn,after.Inn)}:
            value with {RecipientName=Replace(value.RecipientName,Name(before),Name(after)),
                RecipientInn=Replace(value.RecipientInn,before.Inn,after.Inn)};
        if(changed is not PaymentOrder order)return changed;
        return payer?order with {PayerKpp=Replace(order.PayerKpp,before.Kpp,after.Kpp)}:
            order with {RecipientKpp=Replace(order.RecipientKpp,before.Kpp,after.Kpp)};
    }

    /// <summary>Смена лица сбрасывает только его счёт и банковские реквизиты.</summary>
    public static Payment Person(Payment body,bool payer,Choice? choice)
    {
        string name=body is SwiftTransfer && !string.IsNullOrWhiteSpace(choice?.Latin)?choice.Latin:choice?.Name??"";
        var value=Account(body,payer,null);
        value=payer?value with {Payer=choice?.Id,PayerFor=choice?.Id,PayerName=name,PayerInn=choice?.Inn??""}:
            value with {Recipient=choice?.Id,RecipientFor=choice?.Id,RecipientName=name,RecipientInn=choice?.Inn??""};
        return value is PaymentOrder o ? payer?o with {PayerKpp=choice?.Kpp??"",WithoutAccount=null}:o with {RecipientKpp=choice?.Kpp??""}:value;
    }

    /// <summary>Реквизиты счёта и банка вводятся вместе.</summary>
    public static Payment Account(Payment body,bool payer,Choice? choice)
    {
        var next=payer?body with {PayerAccount=choice?.Id,PayerNumber=choice?.Number??""}:
            body with {RecipientAccount=choice?.Id,RecipientNumber=choice?.Number??""};
        if(payer && next is DatedPayment dated)next=dated with { PayerBank=choice?.Bank };
        if(next is not PaymentOrder o)return next;
        return payer?o with {PayerBic=choice?.Bic??"",PayerClearing=choice?.Clearing??"",PayerBranch=choice?.Branch??"",
            PayerBankName=choice?.Name??"",WithoutAccount=choice==null?o.WithoutAccount:null}:
            o with {RecipientBic=choice?.Bic??"",RecipientClearing=choice?.Clearing??"",RecipientBranch=choice?.Branch??"",
                RecipientBankName=choice?.Name??""};
    }
}
