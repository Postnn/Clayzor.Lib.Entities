namespace Clayzor.Lib.Entities.Documents.SZ;

/// <summary>Общие платёжные реквизиты без номера и даты архивной карточки.</summary>
public abstract record Memo
{
    /// <summary>Дата оплаты.</summary>
    public DateOnly? Due { get; init; }
    /// <summary>Сумма.</summary>
    public decimal? Amount { get; init; }
    /// <summary>Плательщик.</summary>
    public int? Payer { get; init; }
    /// <summary>Получатель.</summary>
    public int? Recipient { get; init; }
    /// <summary>р./с..</summary>
    public int? Account { get; init; }
    /// <summary>Валюта суммы.</summary>
    public int? Currency { get; init; }
    /// <summary>Назначение платежа.</summary>
    public string Purpose { get; init; } = "";
}

/// <summary>Стороны «за» существуют независимо от полномочий подписи.</summary>
public abstract record Commercial : Memo
{
    /// <summary>Источники новых строк только в текущем вводе. В архивные поля не записываются.</summary>
    public System.Collections.Immutable.ImmutableDictionary<int,BasisEffect>? Effects {get;init;}
    /// <summary>Исключённые архивные суммы до сохранения. Повторный выбор отменяет локальное удаление.</summary>
    public System.Collections.Immutable.ImmutableDictionary<int,BasisEffect>? RemovedEffects {get;init;}
    /// <summary>Весь исходный состав выбранных фактур для сверки на границе записи.</summary>
    public System.Collections.Immutable.ImmutableDictionary<int,System.Collections.Immutable.ImmutableArray<int>>? InvoiceSources {get;init;}
    /// <summary>Плательщик за.</summary>
    public int? PayerFor { get; init; }
    /// <summary>Получатель за.</summary>
    public int? RecipientFor { get; init; }
    /// <summary>Заявка.</summary>
    public int? Request { get; init; }
}

/// <summary>Налоговые реквизиты с сохранением ведущих нулей.</summary>
public abstract record Fiscal : Memo
{
    /// <summary>Период.</summary>
    public string Period { get; init; } = "";
    /// <summary>Статус налогоплательщика.</summary>
    public int? Status { get; init; }
    /// <summary>ОКАТО получателя.</summary>
    public string Okato { get; init; } = "";
    /// <summary>ОКТМО получателя.</summary>
    public string Oktmo { get; init; } = "";
}

/// <summary>Рублёвая оплата через банк РФ.</summary>
public sealed record Domestic : Commercial
{
    /// <summary>Ставка НДС.</summary>
    public int? Vat { get; init; }
    /// <summary>Конвертация в рубли.</summary>
    public int? Mode { get; init; }
    /// <summary>доп.% или курс конвертации.</summary>
    public decimal? Rate { get; init; }
}

/// <summary>Рублёвая оплата через иностранный банк.</summary>
public sealed record Correspondent : Commercial
{
    /// <summary>Конвертация в рубли.</summary>
    public int? Mode { get; init; }
    /// <summary>доп.% или курс конвертации.</summary>
    public decimal? Rate { get; init; }
    /// <summary>р/с банка (типа K или N).</summary>
    public int? CorrespondentAccount { get; init; }
    /// <summary>Ставка НДС.</summary>
    public int? Vat { get; init; }
}

/// <summary>Валютная оплата.</summary>
public sealed record CurrencyTransfer : Commercial
{
    /// <summary>кор./с..</summary>
    public int? CorrespondentAccount { get; init; }
    /// <summary>Валюта платежа.</summary>
    public int? PaymentCurrency { get; init; }
    /// <summary>Плательщик банковской комиссии банков корреспондентов.</summary>
    public int? Commission { get; init; }
}

/// <summary>Оплата налогов.</summary>
public sealed record TaxPayment : Fiscal
{
    /// <summary>Вид налога.</summary>
    public int? TaxKind { get; init; }
    /// <summary>КБК.</summary>
    public string Kbk { get; init; } = "";
}

/// <summary>Страховые взносы.</summary>
public sealed record Contributions : Fiscal
{
    /// <summary>РегистрНомер1.</summary>
    public string Reg7 { get; init; } = "";
    /// <summary>РегистрНомер2.</summary>
    public string Reg6 { get; init; } = "";
    /// <summary>РегистрНомер3.</summary>
    public string Reg5 { get; init; } = "";
    /// <summary>РегистрНомер4.</summary>
    public string Reg4 { get; init; } = "";
    /// <summary>РегистрНомер5.</summary>
    public string Reg3 { get; init; } = "";
    /// <summary>РегистрНомер6.</summary>
    public string Reg2 { get; init; } = "";
    /// <summary>РегистрНомер7.</summary>
    public string Reg1 { get; init; } = "";
    /// <summary>Сумма1.</summary>
    public decimal? Sum1 { get; init; }
    /// <summary>Сумма2.</summary>
    public decimal? Sum2 { get; init; }
    /// <summary>Сумма3.</summary>
    public decimal? Sum3 { get; init; }
    /// <summary>Сумма4.</summary>
    public decimal? Sum4 { get; init; }
    /// <summary>Сумма5.</summary>
    public decimal? Sum5 { get; init; }
    /// <summary>Сумма6.</summary>
    public decimal? Sum6 { get; init; }
    /// <summary>Сумма7.</summary>
    public decimal? Sum7 { get; init; }
    /// <summary>Распределяемая сумма.</summary>
    public decimal? Distributed { get; init; }
}
