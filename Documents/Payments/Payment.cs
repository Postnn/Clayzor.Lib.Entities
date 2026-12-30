namespace Clayzor.Lib.Entities.Documents.Payments;

/// <summary>Общие реквизиты платежа.</summary>
public abstract record Payment
{
    /// <summary>Только ключ исходной строки в защищённом вводе. Не является полем архива или полномочием.</summary>
    public int? ExchangeSource {get;init;}
    /// <summary>Плательщик.</summary>
    public int? Payer { get; init; }
    /// <summary>Получатель.</summary>
    public int? Recipient { get; init; }
    /// <summary>Счет плательщика.</summary>
    public int? PayerAccount { get; init; }
    /// <summary>Счет получателя.</summary>
    public int? RecipientAccount { get; init; }
    /// <summary>Валюта.</summary>
    public int? Currency { get; init; }
    /// <summary>Плательщик текст.</summary>
    public string PayerName { get; init; } = "";
    /// <summary>Получатель текст.</summary>
    public string RecipientName { get; init; } = "";
    /// <summary>ИНН плательщика.</summary>
    public string PayerInn { get; init; } = "";
    /// <summary>Номер счета плательщика.</summary>
    public string PayerNumber { get; init; } = "";
    /// <summary>ИНН получателя.</summary>
    public string RecipientInn { get; init; } = "";
    /// <summary>Номер счета получателя.</summary>
    public string RecipientNumber { get; init; } = "";
    /// <summary>Назначение платежа.</summary>
    public string Purpose { get; init; } = "";
    /// <summary>Сумма.</summary>
    public decimal? Amount { get; init; }
    /// <summary>НДС %.</summary>
    public int? VatCode { get; init; }
    /// <summary>НДС сумма.</summary>
    public decimal? Tax { get; init; }
    /// <summary>Плательщик за.</summary>
    public int? PayerFor { get; init; }
    /// <summary>Курс.</summary>
    public decimal? Rate { get; init; }
    /// <summary>Получатель за.</summary>
    public int? RecipientFor { get; init; }
}

/// <summary>Платёж с двумя банковскими датами.</summary>
public abstract record DatedPayment : Payment
{
    /// <summary>Дата поступления.</summary>
    public DateOnly? Received { get; init; }
    /// <summary>Дата оплаты.</summary>
    public DateOnly? Paid { get; init; }
    /// <summary>Код банка плательщика.</summary>
    public int? PayerBank { get; init; }
}

/// <summary>Рублёвое поручение.</summary>
public sealed record PaymentOrder : DatedPayment
{
    /// <summary>БИК банка плательщика.</summary>
    public string PayerBic { get; init; } = "";
    /// <summary>Номер счета банка плательщика.</summary>
    public string PayerClearing { get; init; } = "";
    /// <summary>Название банка плательщика.</summary>
    public string PayerBankName { get; init; } = "";
    /// <summary>БИК банка получателя.</summary>
    public string RecipientBic { get; init; } = "";
    /// <summary>Номер счета банка получателя.</summary>
    public string RecipientClearing { get; init; } = "";
    /// <summary>Название банка получателя.</summary>
    public string RecipientBankName { get; init; } = "";
    /// <summary>КПП плательщика.</summary>
    public string PayerKpp { get; init; } = "";
    /// <summary>КПП получателя.</summary>
    public string RecipientKpp { get; init; } = "";
    /// <summary>Отделение банка плательщика.</summary>
    public string PayerBranch { get; init; } = "";
    /// <summary>Отделение банка получателя.</summary>
    public string RecipientBranch { get; init; } = "";
    /// <summary>Код БК.</summary>
    public string Kbk { get; init; } = "";
    /// <summary>ОКАТО.</summary>
    public string Okato { get; init; } = "";
    /// <summary>Период налога.</summary>
    public string Period { get; init; } = "";
    /// <summary>Оплата без открытия счета.</summary>
    public bool? WithoutAccount { get; init; }
}

/// <summary>Валютный перевод.</summary>
public sealed record SwiftTransfer : DatedPayment
{
    /// <summary>Сумма прихода.</summary>
    public decimal? Credit { get; init; }
    /// <summary>ОплачивающийПотери.</summary>
    public int? LossBearer { get; init; }
}

/// <summary>Мемориальный ордер.</summary>
public sealed record MemorialOrder : Payment
{
}
