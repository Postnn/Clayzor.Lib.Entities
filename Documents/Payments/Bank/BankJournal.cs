using System.Collections.Immutable;
using System.Globalization;
using System.Xml;

namespace Clayzor.Lib.Entities.Documents.Payments.Bank;

/// <summary>Разрешённое назначение БК без сведений о ключах и локальных путях.</summary>
public sealed record BankClient(int Id,int Organization,int Bank,string Company,string Title,string Inn,DateTime Stamp);

/// <summary>Фильтр журнала. Обе календарные границы включены.</summary>
public sealed record BankPeriod(int Organization,int? Client,DateOnly Start,DateOnly End)
{
    internal void Validate()
    {
        if(Organization<=0 || Client<=0 || Start.Year<1753 || Start>End || End==DateOnly.MaxValue)
            throw new DocumentRuleException("Проверьте организацию, БК и период.");
    }
    internal object Parameters(int bank)=>new {Org=Organization,Bank=bank,Start=Start.ToDateTime(default),Until=End.AddDays(1).ToDateTime(default)};
}

/// <summary>Снимок документа с версиями обеих частей и результатом проверки завершения.</summary>
public sealed record ArchiveRow
{
    /// <summary>Ключ карточки.</summary>
    public int DocumentId {get;init;}
    /// <summary>Тип платежа.</summary>
    public int Kind {get;init;}
    /// <summary>Номер как строка.</summary>
    public string Number {get;init;}="";
    /// <summary>Дата документа.</summary>
    public DateTime Date {get;init;}
    /// <summary>Версия карточки.</summary>
    public DateTime HeaderStamp {get;init;}
    /// <summary>Версия тела.</summary>
    public DateTime Stamp {get;init;}
    /// <summary>Списание.</summary>
    public decimal Amount {get;init;}
    /// <summary>Код фактического плательщика.</summary>
    public int Payer {get;init;}
    /// <summary>Код фактического получателя.</summary>
    public int Recipient {get;init;}
    /// <summary>Склад плательщика.</summary>
    public int? DebitAccount {get;init;}
    /// <summary>Склад получателя.</summary>
    public int? CreditAccount {get;init;}
    /// <summary>Наименование плательщика в ЭФ.</summary>
    public string PayerName {get;init;}="";
    /// <summary>Наименование получателя в ЭФ.</summary>
    public string RecipientName {get;init;}="";
    /// <summary>Текст счёта списания.</summary>
    public string Debit {get;init;}="";
    /// <summary>Текст счёта зачисления.</summary>
    public string Credit {get;init;}="";
    /// <summary>Оплата без открытия счёта.</summary>
    public bool WithoutAccount {get;init;}
    /// <summary>Назначение из сохранённой ЭФ.</summary>
    public string Purpose {get;init;}="";
    /// <summary>Идентификатор бюджетной классификации.</summary>
    public string Kbk {get;init;}="";
    /// <summary>Буквенный код.</summary>
    public string Currency {get;init;}="";
    /// <summary>Есть завершающая подпись ЭФ.</summary>
    public bool Finished {get;init;}
    /// <summary>Загрузка известна, в том числе за пределами периода.</summary>
    public bool Loaded {get;init;}
}

/// <summary>Снимок записи обмена. Id не является архивным ключом.</summary>
public sealed record ExchangeRow
{
    /// <summary>Ключ обмена.</summary>
    public int Id {get;init;}
    /// <summary>Выбранный БК.</summary>
    public int Client {get;init;}
    /// <summary>Архивная привязка.</summary>
    public int? DocumentId {get;init;}
    /// <summary>Строковый номер.</summary>
    public string Number {get;init;}="";
    /// <summary>Дата документа.</summary>
    public DateTime Date {get;init;}
    /// <summary>Положительная сумма выписки.</summary>
    public decimal Amount {get;init;}
    /// <summary>Входящий перевод.</summary>
    public bool Incoming {get;init;}
    /// <summary>Момент выгрузки UTC.</summary>
    public DateTime? Exported {get;init;}
    /// <summary>Момент загрузки UTC.</summary>
    public DateTime? Imported {get;init;}
    /// <summary>Момент сопоставления UTC.</summary>
    public DateTime? Linked {get;init;}
    /// <summary>Отправитель в выписке.</summary>
    public string PayerName {get;init;}="";
    /// <summary>Получатель в выписке.</summary>
    public string RecipientName {get;init;}="";
    /// <summary>Списание.</summary>
    public string Debit {get;init;}="";
    /// <summary>Зачисление.</summary>
    public string Credit {get;init;}="";
    /// <summary>ИНН отправителя.</summary>
    public string PayerInn {get;init;}="";
    /// <summary>ИНН получателя.</summary>
    public string RecipientInn {get;init;}="";
    /// <summary>Подобранное лицо плательщика.</summary>
    public int? Payer {get;init;}
    /// <summary>Подобранное лицо получателя.</summary>
    public int? Recipient {get;init;}
    /// <summary>Подобранный склад плательщика.</summary>
    public int? DebitAccount {get;init;}
    /// <summary>Подобранный склад получателя.</summary>
    public int? CreditAccount {get;init;}
    /// <summary>XML обмена, не передаётся в адрес или черновик.</summary>
    public string? Payload {get;init;}
    /// <summary>Загрузил.</summary>
    public int? ImportedBy {get;init;}
    /// <summary>Выгрузил.</summary>
    public int? ExportedBy {get;init;}
    /// <summary>Сопоставил.</summary>
    public int? LinkedBy {get;init;}
    /// <summary>Плательщик по ЭФ.</summary>
    public string? ArchivePayer {get;init;}
    /// <summary>Получатель по ЭФ.</summary>
    public string? ArchiveRecipient {get;init;}
    /// <summary>Списание в ЭФ.</summary>
    public string? ArchiveDebit {get;init;}
    /// <summary>Зачисление в ЭФ.</summary>
    public string? ArchiveCredit {get;init;}
    /// <summary>Назначение по ЭФ.</summary>
    public string? ArchivePurpose {get;init;}
    /// <summary>Счёт выбранной организации.</summary>
    public string Account=>Incoming?Credit:Debit;
    /// <summary>Валюта расчётного счёта. Непроверенный код не открывает валютную форму.</summary>
    public string CurrencyCode=>Account.Length>=10 && Account[5..8].All(char.IsAsciiDigit)?Account[5..8]:"";
    /// <summary>Только для свободной и загруженной записи с подтверждённой валютой.</summary>
    public int[] Targets(int? currency)=>decimal.Round(Amount,2)!=Amount || DocumentId!=null || Imported==null || string.IsNullOrEmpty(Payload) ||
        CurrencyCode=="" || currency is not >0 ? [] : CurrencyCode=="810" && currency==183?[2066,2339]:
        CurrencyCode=="643" && currency==183?[2339]:CurrencyCode is not ("643" or "810") && currency!=183?[2259,2339]:[];
    /// <summary>Отображение не исполняет XML как разметку и не скрывает другие строки.</summary>
    public string Purpose
    {
        get
        {
            if(string.IsNullOrWhiteSpace(Payload))return "";
            try{return BankCodec.ReadXml(Payload).GetValueOrDefault("NaznacheniePlatezha","");}
            catch(Exception e) when(e is XmlException or ArgumentException or DocumentRuleException){return "Повреждён XML выписки";}
        }
    }

    /// <summary>Составной ключ поиска, применяемый процедурой импорта.</summary>
    public bool SameEntry(StatementRow x)=>Number==x.Number && Date==x.Date.ToDateTime(default) && Amount==x.Amount &&
        Debit==x.Payer.Account && Credit==x.Recipient.Account && PayerInn==x.Payer.Inn && RecipientInn==x.Recipient.Inn;
}

/// <summary>Строка для отображения без смешения ключей разных систем.</summary>
public sealed record BankLine(ArchiveRow? Archive,ExchangeRow? Exchange,int Organization)
{
    /// <summary>Группа, затем дата и числовой фрагмент номера.</summary>
    public int Group=>Exchange==null?1:Archive==null?2:Exchange.Imported==null?3:4;
    /// <summary>Номер документа.</summary>
    public string Number=>Archive?.Number??Exchange!.Number;
    /// <summary>Дата платежа.</summary>
    public DateTime Date=>Archive?.Date??Exchange!.Date;
    /// <summary>У перевода себе приоритет у прихода.</summary>
    public bool Incoming=>Archive==null?Exchange!.Incoming:Archive.Recipient==Organization;
    /// <summary>Контрагент по направлению.</summary>
    public string Counterparty=>Incoming?Archive?.PayerName??Exchange!.PayerName:Archive?.RecipientName??Exchange!.RecipientName;
    /// <summary>Значение без знака.</summary>
    public decimal Amount=>Archive?.Amount??Exchange!.Amount;
    /// <summary>Текст платежа.</summary>
    public string Purpose=>Archive?.Purpose??Exchange!.Purpose;
    /// <summary>Локальная доступность выбора. При выполнении источник перечитывается.</summary>
    public bool CanExport=>Archive is {Kind:2066,Finished:false,Loaded:false} a && a.Payer==Organization && Exchange?.Imported==null;
    /// <summary>Не объединять документы по сумме или по одному номеру.</summary>
    public static bool Match(int organization,ArchiveRow a,ExchangeRow x)=>
        x.DocumentId==null && x.Imported!=null && a.DocumentId>0 && a.Kind is 2066 or 2259 or 2339 &&
        a.Number==x.Number && a.Date==x.Date && a.Amount==x.Amount && a.Credit==x.Credit &&
        (a.Kind==2066 && a.WithoutAccount || a.Debit==x.Debit) && organization==(x.Incoming?a.Recipient:a.Payer);

    /// <summary>Отдельные проекции архива и свободной выписки с устойчивым порядком страниц.</summary>
    public static BankLine[] Compose(int organization,IEnumerable<ArchiveRow> archive,IEnumerable<ExchangeRow> rows)
    {
        var entries=rows.ToArray();
        var lookup=entries.Where(x=>x.DocumentId!=null).ToDictionary(x=>x.DocumentId!.Value);
        return archive.Select(x=>new BankLine(x,lookup.GetValueOrDefault(x.DocumentId),organization))
            .Concat(entries.Where(x=>x.DocumentId==null).Select(x=>new BankLine(null,x,organization)))
            .OrderBy(x=>x.Group).ThenBy(x=>x.Date)
            .ThenBy(x=>long.TryParse(string.Concat(x.Number.Where(char.IsAsciiDigit)),NumberStyles.None,CultureInfo.InvariantCulture,out var n)?n:0)
            .ThenBy(x=>x.Archive?.DocumentId??x.Exchange!.Id).ToArray();
    }
}

/// <summary>Снимок выдачи страницы. Подтверждение проверяет те же версии.</summary>
public sealed record Journal(BankPeriod Filter,BankClient? Client,int Actor,ImmutableArray<BankLine> Lines,bool Network,bool CanMatch);

/// <summary>Подготовленные байты и фиксированный состав одного запроса.</summary>
public sealed record BankPackage(Journal Source,ImmutableArray<int> Ids,ImmutableArray<byte> Bytes);

/// <summary>Проверка выписки привязана к владельцу и разрешённому клиенту.</summary>
public sealed record BankPreview(int Actor,BankClient Client,Statement Statement,ImmutableArray<byte> Bytes);

/// <summary>Приём и выпуск осуществляются разными командами с проверкой на сервере.</summary>
public interface IBankJournal
{
    /// <summary>Только доступные активные БК.</summary>
    Task<BankClient[]> Clients(CancellationToken ct);
    /// <summary>Архив и выбранная выписка.</summary>
    Task<Journal> Load(BankPeriod filter,CancellationToken ct);
    /// <summary>Строго заданный ключ или выборка документа.</summary>
    Task<ExchangeRow[]> Details(int? record,int? document,int? client,CancellationToken ct);
    /// <summary>Проверенная валюта счёта БК.</summary>
    Task<int?> Currency(ExchangeRow row,CancellationToken ct);
    /// <summary>Проверка загруженных байтов.</summary>
    Task<BankPreview> Preview(int client,int organization,byte[] bytes,CancellationToken ct);
    /// <summary>Одна транзакция для всех пригодных строк.</summary>
    Task<DateOnly[]> Import(BankPreview preview,CancellationToken ct);
    /// <summary>Сверка и подготовка, без отметки выдачи.</summary>
    Task<BankPackage> Prepare(Journal source,int[] ids,CancellationToken ct);
    /// <summary>Отметить только проверенный выданный пакет.</summary>
    Task Mark(BankPackage package,CancellationToken ct);
    /// <summary>Сопоставить или снять одну явную пару.</summary>
    Task Pair(Journal source,int record,int document,bool remove,CancellationToken ct);
    /// <summary>Принять явный набор сопоставлений одной транзакцией.</summary>
    Task MatchAll(Journal source,IReadOnlyList<(int Record,int Document)> pairs,CancellationToken ct);
}
