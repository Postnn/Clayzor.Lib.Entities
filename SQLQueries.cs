using Dapper;

namespace Clayzor.Lib.Entities;

/// <summary>
/// Именованные SQL-константы. Каждая содержит полный текст запроса с -- комментариями.
/// Именование: SELECT_{Данные}, INSERT_{Таблица}, UPDATE_{Таблица}, DELETE_{Таблица}, SP_{Имя}, FN_{Имя}.
/// </summary>
public static class SQLQueries
{
    // Снятие финальной подписи СЗ допускает только доказанное отсутствие проводок.
    internal const string SzNoTransactions = """
        SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.vwДокументы d
                          WHERE d.КодДокумента=@Id AND d.КодТипаДокумента=@Type)
                     AND EXISTS (SELECT 1 FROM Инвентаризация.dbo.Сотрудники WHERE КодСотрудника=@Actor AND SID=SUSER_SID())
                     AND NOT EXISTS (SELECT 1 FROM dbo.Транзакции WITH(HOLDLOCK) WHERE КодДокументаПодтверждения=@Id)
                    THEN 1 ELSE 0 END
        """;

    // Разрешённые имена заданы в сборке. Новая каскадная связь или ограничение видимости закрывает действие.
    private static readonly (string Table,string Column)[] SzCascades =
    [
        ("ДвиженияНаСкладах","КодДокумента"),
        ("ДокументыДоговораОказанияУслуг","КодДокументаДоговораОказанияУслуг"),
        ("ЖДСтанцииПогранперехода","КодДокумента"),("НаборыПланируемые","КодДокумента"),
        ("ОказанныеУслуги","КодДокумента"),("ОтправкаВагоновДокументы","КодДокумента"),
        ("ПозицииАктовСписанияОборудования","КодДокумента"),("ПозицииДоговоров","КодДокумента"),
        ("ПозицииЗаявокНаОтгрузку","КодДокумента"),("ПозицииЗаявокНаПокупку","КодДокумента"),
        ("ПозицииОплат","КодДокумента"),("ПозицииОплатПоБюджету","КодДокумента"),
        ("ПозицииПрайсЛистов","КодДокумента"),("ПозицииПретензий","КодДокумента"),
        ("ПозицииСлужебокНаОплату","КодДокумента"),("ПозицииСлужебокПоБюджету","КодДокумента"),
        ("ПозицииСчетовНаПредоплату","КодДокумента"),("ПозицииУказанийИТДопПараметры","КодДокумента"),
        ("ПозицииУказанийИТПапки","КодДокумента"),("ПозицииУказанийИТРоли","КодДокумента"),
        ("ПозицииУказанийИТТипыЛиц","КодДокумента"),("ПродуктыВыходаПроцессингов","КодПроцессинга")
    ];

    internal static readonly string SzArchiveAccess = """
        SELECT CASE WHEN HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','VIEW DEFINITION')=1
           AND OBJECT_ID(N'dbo.ДокументыДанные','U') IS NOT NULL
           AND OBJECT_ID(N'dbo.vwДокументыДанные','V') IS NOT NULL
           AND NOT EXISTS (SELECT 1 FROM sys.triggers WHERE parent_id=OBJECT_ID(N'dbo.vwДокументыДанные')
              AND OBJECTPROPERTY(object_id,'ExecIsDeleteTrigger')=1 AND is_disabled=0)
           AND (SELECT COUNT(*) FROM sys.triggers WHERE parent_id=OBJECT_ID(N'dbo.ДокументыДанные')
              AND OBJECTPROPERTY(object_id,'ExecIsDeleteTrigger')=1 AND is_disabled=0)=2
           AND EXISTS (SELECT 1 FROM sys.triggers WHERE name=N'tДокументыДанные_InsteadofDel'
              AND parent_id=OBJECT_ID(N'dbo.ДокументыДанные') AND is_instead_of_trigger=1 AND is_disabled=0)
           AND EXISTS (SELECT 1 FROM sys.triggers WHERE name=N'tДокументыДанные_Del'
              AND parent_id=OBJECT_ID(N'dbo.ДокументыДанные') AND is_instead_of_trigger=0 AND is_disabled=0)
           AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys k
             JOIN sys.foreign_key_columns c ON c.constraint_object_id=k.object_id
             WHERE k.referenced_object_id=OBJECT_ID(N'dbo.ДокументыДанные')
              AND k.delete_referential_action<>0 AND (COL_NAME(c.parent_object_id,c.parent_column_id) IS NULL
                   OR COL_NAME(c.referenced_object_id,c.referenced_column_id) IS NULL OR NOT (
        """ + string.Join(" OR ",SzCascades.Select(x=>
          $"(c.parent_object_id=OBJECT_ID(N'dbo.{x.Table}') AND COL_NAME(c.parent_object_id,c.parent_column_id)=N'{x.Column}' AND COL_NAME(c.referenced_object_id,c.referenced_column_id)=N'КодДокумента')")) +
        "))) AND " + string.Join(" AND ",SzCascades.Select(x=>x.Table).Concat(
           ["ДокументыДанные","ИзображенияДокументов","СвязиДокументов","ПозицииЗаявокМТР","БанкКлиентДокументы"])
           .Select(x=>$"HAS_PERMS_BY_NAME(N'dbo.{x}','OBJECT','SELECT')=1")) + " THEN 1 ELSE 0 END";

    // При повторном запросе после удаления @Stamp пуст. Физическое тело должно исчезнуть, а все сканы остаться.
    internal static readonly string SzArchiveSafe = """
        SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.vwДокументы WITH(HOLDLOCK)
                          WHERE КодДокумента=@Id AND КодТипаДокумента=@Type AND Защищен=0)
          AND (@Stamp IS NOT NULL AND EXISTS (SELECT 1 FROM dbo.ДокументыДанные WITH(HOLDLOCK)
                           WHERE КодДокумента=@Id AND Изменено=@Stamp)
             OR @Stamp IS NULL AND NOT EXISTS (SELECT 1 FROM dbo.ДокументыДанные WITH(HOLDLOCK) WHERE КодДокумента=@Id))
          AND (SELECT COUNT(*) FROM dbo.ИзображенияДокументов WITH(HOLDLOCK) WHERE КодДокумента=@Id)=@Count
          AND NOT EXISTS (SELECT 1 FROM dbo.ИзображенияДокументов WITH(HOLDLOCK)
                           WHERE КодДокумента=@Id AND (КодПечатнойФормы IS NOT NULL OR КодИзображенияДокумента NOT IN @Images))
          AND NOT EXISTS (SELECT 1 FROM dbo.СвязиДокументов WITH(HOLDLOCK)
                           WHERE КодДокументаОснования=@Id OR КодДокументаВытекающего=@Id)
          AND NOT EXISTS (SELECT 1 FROM dbo.ПодписиДокументов WITH(HOLDLOCK) WHERE КодДокумента=@Id)
          AND NOT EXISTS (SELECT 1 FROM dbo.ПозицииЗаявокМТР WITH(HOLDLOCK) WHERE КодДокумента=@Id)
          AND NOT EXISTS (SELECT 1 FROM dbo.БанкКлиентДокументы WITH(HOLDLOCK) WHERE КодДокумента=@Id)
        """ + string.Concat(SzCascades.Select(x=>$" AND NOT EXISTS(SELECT 1 FROM dbo.[{x.Table}] WITH(HOLDLOCK) WHERE [{x.Column}]=@Id)"))+
        " THEN 1 ELSE 0 END";

    internal const string SzInvoice = """
        SELECT ISNULL(d.КодДокумента,0) Id,ISNULL(d.КодТипаДокумента,0) Kind
        FROM dbo.vwДокументы f
        JOIN dbo.vwДокументыДанные v ON v.КодДокумента=f.КодДокумента
        JOIN dbo.vwСвязиДокументов x ON x.КодДокументаВытекающего=f.КодДокумента AND x.КодПоляДокумента=791
        LEFT JOIN dbo.vwДокументы d ON d.КодДокумента=x.КодДокументаОснования
        WHERE f.КодДокумента=@Manager AND f.КодТипаДокумента=2070
        ORDER BY x.ПорядокОснования,x.КодСвязиДокументов
        """;

    internal const string SzBreakdown = """
        SELECT rows.Item Id,SUM(rows.Gross) Amount,SUM(rows.Tax) Fraction
        FROM dbo.vwДокументы d JOIN (
            SELECT КодДокумента,КодСтавкиНДС Item,Всего Gross,СуммаНДС Tax
            FROM dbo.vwПозицииСчетовНаПредоплату WHERE КодДокумента=@Manager AND @Kind=2283
            UNION ALL
            SELECT КодДокумента,КодСтавкиНДС,Всего,Всего-СуммаБезНДС
            FROM dbo.vwОказанныеУслуги WHERE КодДокумента=@Manager AND @Kind IN (2078,2145)
            UNION ALL
            SELECT КодДокумента,КодСтавкиНДС,Всего,Всего-СуммаБезНДС
            FROM dbo.vwДвиженияНаСкладах WHERE КодДокумента=@Manager AND @Kind IN (2078,2145)
            UNION ALL
            SELECT КодДокумента,@Other,СуммаБезНДС,0
            FROM dbo.vwПозицииПретензий WHERE КодДокумента=@Manager AND @Kind=2176
        ) rows ON d.КодДокумента=rows.КодДокумента
        WHERE d.КодТипаДокумента=@Kind GROUP BY rows.Item ORDER BY rows.Item
        """;

    internal const string SzWorking = """
        SELECT dbo.fn_РабочиеДни(@Date,DATEADD(day,1,@Date),188) Id
        """;

    // Справочник ДС лица не отдаёт пути, пароли и параметры соединений БК.
    internal const string PaymentClients = """
        SELECT b.КодБанкКлиента Id,b.КодЛицаРаспорядителя Organization,b.КодЛицаБанка Bank,
               b.Лицо Company,b.Банк Title,p.ИНН Inn,b.Изменено Stamp
        FROM dbo.vwБанкКлиенты b JOIN dbo.vwЛица p ON p.КодЛица=b.КодЛицаРаспорядителя
        JOIN dbo.vwЛица k ON k.КодЛица=b.КодЛицаБанка
        WHERE b.КодТипаБанкКлиента=1 AND (@Client IS NULL OR b.КодБанкКлиента=@Client) AND (@Org IS NULL OR b.КодЛицаРаспорядителя=@Org)
          AND b.ОткрытСчёт<=CONVERT(date,GETDATE()) AND (b.ЗакрытСчёт IS NULL OR b.ЗакрытСчёт>CONVERT(date,GETDATE()))
          AND b.ОткрытБанкКлиент<=CONVERT(date,GETDATE()) AND (b.УдалёнБанкКлиент IS NULL OR b.УдалёнБанкКлиент>CONVERT(date,GETDATE()))
        ORDER BY b.Лицо,b.Банк,b.КодБанкКлиента
        """;
    internal static readonly string BankClientsInArchive=PaymentClients.Replace("dbo.","Справочники.dbo.");
    internal const string BankCurrency="SELECT КодВалюты FROM Справочники.dbo.Валюты WHERE КодКлассификатораЦифр=@code";
    internal const string BankNetwork = "SELECT dbo.fn_РабочаяСеть(@ip)";
    internal const string BankPartyCandidates = """
        SELECT s.КодСклада Id,s.КодРаспорядителя Manager,s.КодХранителя Bank,s.КодРесурса Currency,
               s.Склад Number,s.IBAN Title
        FROM dbo.vwСклады s JOIN dbo.vwЛица p ON p.КодЛица=s.КодРаспорядителя
        WHERE (@owner IS NULL OR s.КодРаспорядителя=@owner) AND (@bank IS NULL OR s.КодХранителя=@bank)
          AND (@inn='' OR p.ИНН=@inn) AND (s.Склад=@number OR s.IBAN=@number)
          AND s.КодРесурса=@currency AND s.КодТипаСклада<11
          AND (s.От IS NULL OR s.От<=@day) AND (s.До IS NULL OR s.До>@day)
          AND dbo.fn_Лица_УровеньДоступа(p.КодЛица)>0
        """;
    internal static readonly string BankPartyCandidatesInArchive=BankPartyCandidates.Replace("dbo.","Справочники.dbo.");
    internal const string BankAccount = """
        SELECT s.КодСклада Id,s.КодРаспорядителя Manager,s.КодХранителя Bank,s.КодРесурса Currency,
               s.Склад Number,s.IBAN Title
        FROM Справочники.dbo.vwСклады s
        WHERE s.КодРаспорядителя=@Org AND s.КодХранителя=@Bank AND (s.Склад=@number OR s.IBAN=@number)
          AND s.КодТипаСклада<11 AND (s.От IS NULL OR s.От<=CONVERT(date,GETDATE()))
          AND (s.До IS NULL OR s.До>CONVERT(date,GETDATE()))
        """;
    internal const string BankArchive = """
        SELECT d.КодДокумента DocumentId,d.КодТипаДокумента Kind,d.НомерДокумента Number,d.ДатаДокумента [Date],
          d.Изменено HeaderStamp,v.Изменено Stamp,v.Money1 Amount,v.КодЛица3 Payer,v.КодЛица4 Recipient,
          v.КодСклада1 DebitAccount,v.КодСклада2 CreditAccount,v.Text300_1 PayerName,v.Text300_2 RecipientName,
          CASE WHEN d.КодТипаДокумента=2066 THEN v.Text50_3 ELSE v.Text50_1 END Debit,
          CASE WHEN d.КодТипаДокумента=2066 THEN v.Text50_7 ELSE v.Text50_2 END Credit,
          CASE WHEN d.КодТипаДокумента=2066 AND v.Flag1=1 THEN 1 ELSE 0 END WithoutAccount,
          v.Text1000_1 Purpose,v.Text300_7 Kbk,c.КодКлассификатораБукв Currency,
          CASE WHEN EXISTS(SELECT 1 FROM dbo.ПодписиДокументов p WHERE p.КодДокумента=d.КодДокумента
             AND p.ТипПодписи=1 AND p.КодИзображенияДокумента IS NULL) THEN 1 ELSE 0 END Finished,
          CASE WHEN EXISTS(SELECT 1 FROM dbo.vwБанкКлиентДокументы z WHERE z.КодДокумента=d.КодДокумента
              AND z.ДатаЗагрузки IS NOT NULL) THEN 1 ELSE 0 END Loaded
        FROM dbo.vwДокументы d JOIN dbo.vwДокументыДанные v ON d.КодДокумента=v.КодДокумента
        LEFT JOIN Справочники.dbo.vwСклады a ON a.КодСклада=v.КодСклада1
        LEFT JOIN Справочники.dbo.vwСклады b ON b.КодСклада=v.КодСклада2
        LEFT JOIN Справочники.dbo.Валюты c ON c.КодВалюты=v.КодРесурса1
        WHERE d.КодТипаДокумента IN (2066,2259,2339) AND d.ДатаДокумента>=@Start AND d.ДатаДокумента<@Until
          AND (@Org=v.КодЛица3 AND @Bank=CASE WHEN d.КодТипаДокумента=2339 THEN a.КодХранителя ELSE ISNULL(v.КодЛица5,a.КодХранителя) END
            OR @Org=v.КодЛица4 AND @Bank IN (v.КодЛица4,b.КодХранителя))
        """;
    internal const string BankRows = """
        SELECT r.КодБанкКлиентДокумента Id,r.КодБанкКлиента Client,r.КодДокумента DocumentId,r.НомерДокумента Number,
            r.ДатаДокумента [Date],r.Сумма Amount,r.Входящий Incoming,r.ДатаВыгрузки Exported,r.ДатаЗагрузки Imported,
            r.ДатаСопоставления Linked,r.НазваниеПлательщикаБК PayerName,r.НазваниеПолучателяБК RecipientName,
            r.СчетПлательщикаБК Debit,r.СчетПолучателяБК Credit,r.ИННПлательщикаБК PayerInn,r.ИННПолучателяБК RecipientInn,
            r.КодЛицаПлательщика Payer,r.КодЛицаПолучателя Recipient,r.КодСчетаПлательщика DebitAccount,r.КодСчетаПолучателя CreditAccount,
            r.КодСотрудникаВыгружавшего ExportedBy,r.КодСотрудникаЗагружавшего ImportedBy,
            r.КодСотрудникаСопоставившего LinkedBy,r.НазваниеПлательщика ArchivePayer,r.НазваниеПолучателя ArchiveRecipient,
            r.СчетПлательщика ArchiveDebit,r.СчетПолучателя ArchiveCredit,v.Text1000_1 ArchivePurpose,
            CONVERT(varchar(max),r.ИсходныеДанные) Payload
        FROM dbo.vwБанкКлиентДокументы r
        LEFT JOIN dbo.vwДокументыДанные v ON v.КодДокумента=r.КодДокумента
        JOIN Справочники.dbo.vwБанкКлиенты b ON r.КодБанкКлиента=b.КодБанкКлиента
        WHERE b.КодТипаБанкКлиента=1 AND (@Client IS NULL OR r.КодБанкКлиента=@Client)
          AND (@Record IS NULL OR r.КодБанкКлиентДокумента=@Record)
          AND (@Document IS NULL OR r.КодДокумента=@Document)
          AND (@Start IS NULL OR r.ДатаДокумента>=@Start AND r.ДатаДокумента<@Until)
          AND (r.КодДокумента IS NULL OR EXISTS (SELECT 1 FROM dbo.vwДокументы d WHERE d.КодДокумента=r.КодДокумента))
        """;
    internal const string BankParty = """
        SELECT p.ИНН Inn,s.Склад Account,b.БИК Bic,b.КорСчет Clearing,bank.КраткоеНазваниеРус Bank,
          CASE WHEN p.ТипЛица=2 THEN personal.ФИОРус ELSE company.КраткоеНазваниеРус END Name,
          CASE WHEN p.ТипЛица=2 THEN personal.КПП ELSE company.КПП END Kpp
        FROM Справочники.dbo.vwЛица p JOIN Справочники.dbo.vwСклады s ON s.КодРаспорядителя=p.КодЛица
        JOIN Справочники.dbo.vwЛица b ON b.КодЛица=s.КодХранителя
        JOIN Справочники.dbo.vwКарточкиЮрЛиц bank ON bank.КодЛица=b.КодЛица AND bank.От<=@Date AND (bank.До IS NULL OR @Date<bank.До)
        LEFT JOIN Справочники.dbo.vwКарточкиЮрЛиц company ON company.КодЛица=p.КодЛица AND company.От<=@Date AND (company.До IS NULL OR @Date<company.До)
        LEFT JOIN Справочники.dbo.vwКарточкиФизЛиц personal ON personal.КодЛица=p.КодЛица AND personal.От<=@Date AND (personal.До IS NULL OR @Date<personal.До)
        WHERE p.КодЛица=@person AND s.КодСклада=@account AND (@bank IS NULL OR s.КодХранителя=@bank)
          AND (s.От IS NULL OR s.От<=CONVERT(date,GETDATE())) AND (s.До IS NULL OR s.До>CONVERT(date,GETDATE()))
        """;
    internal const string BankTax = """
        SELECT d.КодТипаДокумента Kind,COALESCE(NULLIF(v.Text50_3,''),v.Text50_11) Title,v.Int2 Manager
        FROM dbo.vwСвязиДокументов s LEFT JOIN dbo.vwДокументы d ON d.КодДокумента=s.КодДокументаОснования
        LEFT JOIN dbo.vwДокументыДанные v ON v.КодДокумента=d.КодДокумента
        WHERE s.КодДокументаВытекающего=@id AND s.КодПоляДокумента=50
        """;
    internal const string BankSetPair = """
        UPDATE dbo.vwБанкКлиентДокументы SET КодДокумента=@next
        WHERE КодБанкКлиентДокумента=@id AND КодБанкКлиента=@client AND ДатаЗагрузки IS NOT NULL
          AND (КодДокумента=@expected OR @expected IS NULL AND КодДокумента IS NULL);
        SELECT @@ROWCOUNT;
        """;
    internal const string BankSave = "dbo.sp_БанкКлиентДокументы_InsUpd";

    // UPDLOCK на фильтруемом представлении конфликтует с подсказками его вложенных источников.
    // Блокировка одной попытки создания живёт только до завершения общей транзакции.
    internal const string BankLock = """
        DECLARE @result int, @key nvarchar(255);
        SET @key=N'Clayzor.Payment.Exchange.'+CONVERT(nvarchar(12),@id);
        EXEC @result=sys.sp_getapplock @Resource=@key,@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=5000;
        SELECT @result;
        """;
    internal const string PaymentMemoVersion = """
        SELECT COUNT(*) FROM dbo.vwДокументы d WITH (UPDLOCK,HOLDLOCK)
        JOIN dbo.vwДокументыДанные v WITH (UPDLOCK,HOLDLOCK) ON v.КодДокумента=d.КодДокумента
        JOIN dbo.СвязиТиповДокументов l ON l.КодТипаДокументаОснования=d.КодТипаДокумента
        WHERE d.КодДокумента=@id AND d.Изменено=@header AND v.Изменено=@body
          AND l.КодПоляДокумента=@field AND l.ТипСвязи=@mode AND l.КодТипаДокументаВытекающего=@type
        """;
    internal const string PaymentSourceType = "SELECT КодТипаДокумента FROM dbo.vwДокументы WHERE КодДокумента=@id";

    // Снимок на дату для банковского документа. В отличие от СЗ поиск не требует бизнес-проекта у отправителя.
    internal const string PaymentPeople = """
        SELECT TOP(80) p.КодЛица Id,p.ТипЛица Kind,p.ГосОрганизация Government,p.Проверено Verified,
            p.КодТерритории Country,p.ИНН Inn,card.КПП Kpp,card.КраткоеНазваниеЛат Latin,
            COALESCE(NULLIF(card.КраткоеНазваниеРус,''),NULLIF(n.ФИОРус,''),p.Кличка) Name,
            p.Кличка+ISNULL(' · '+NULLIF(p.ИНН,''),'')+ISNULL(' / '+NULLIF(card.КПП,''),'') Title
        FROM dbo.vwЛица p
        OUTER APPLY (SELECT TOP(1) КПП,КраткоеНазваниеРус,КраткоеНазваниеЛат FROM dbo.vwКарточкиЮрЛиц
            WHERE КодЛица=p.КодЛица AND От<=@Date AND (До IS NULL OR @Date<До)
            ORDER BY От DESC,КодКарточкиЮрЛица DESC) card
        OUTER APPLY (SELECT TOP(1) ФИОРус FROM dbo.vwКарточкиФизЛиц
            WHERE КодЛица=p.КодЛица AND От<=@Date AND (До IS NULL OR @Date<До)
            ORDER BY От DESC,КодКарточкиФизЛица DESC) n
        WHERE (@Id IS NULL OR p.КодЛица=@Id)
          AND (@Id IS NOT NULL OR p.Кличка LIKE @Search OR p.ИНН LIKE @Search OR card.КПП LIKE @Search
               OR card.КраткоеНазваниеРус LIKE @Search OR card.КраткоеНазваниеЛат LIKE @Search OR n.ФИОРус LIKE @Search)
          AND (p.ДатаРождения IS NULL OR p.ДатаРождения<=@Date) AND (p.ДатаКонца IS NULL OR p.ДатаКонца>@Date)
          AND dbo.fn_Лица_УровеньДоступа(p.КодЛица)>0
        ORDER BY p.Кличка,p.КодЛица
        """;

    private const string PaymentAccountJoin = $"""
        FROM dbo.vwСклады s JOIN dbo.vwЛица b ON s.КодХранителя=b.КодЛица
        JOIN dbo.vwЛица m ON s.КодРаспорядителя=m.КодЛица
        OUTER APPLY (SELECT TOP(1) КраткоеНазваниеРус,КраткоеНазваниеЛат FROM dbo.vwКарточкиЮрЛиц
            WHERE КодЛица=b.КодЛица AND От<=@Date AND (До IS NULL OR @Date<До)
            ORDER BY От DESC,КодКарточкиЮрЛица DESC) card
        CROSS APPLY (SELECT NULLIF(NULLIF(NULLIF(LTRIM(RTRIM(s.IBAN)),''),'-'),'{Stores.StoreRules.UnknownNumber}') Iban,
                           NULLIF(NULLIF(NULLIF(LTRIM(RTRIM(s.Склад)),''),'-'),'{Stores.StoreRules.UnknownNumber}') Label) names
        CROSS APPLY (SELECT CASE WHEN @Kind=2339 THEN COALESCE(names.Label,names.Iban)
            ELSE COALESCE(names.Iban,names.Label) END Number) usable
        WHERE (@Manager IS NULL OR s.КодРаспорядителя=@Manager) AND (@Other IS NULL OR s.КодХранителя=@Other)
          AND ((@Kind=2066 AND @Currency=183 AND s.КодРесурса=183 AND s.КодТипаСклада BETWEEN 1 AND 9)
            OR (@Kind IN (2259,2339) AND ((@Currency IS NULL AND s.КодТипаСклада BETWEEN 1 AND 7)
                OR @Currency=s.КодРесурса AND s.КодТипаСклада BETWEEN 1 AND 9)))
          AND dbo.fn_Лица_УровеньДоступа(b.КодЛица)>0 AND dbo.fn_Лица_УровеньДоступа(m.КодЛица)>0
          AND (s.От IS NULL OR s.От<=@Date) AND (s.До IS NULL OR @Date<s.До)
          AND (b.ДатаКонца IS NULL OR b.ДатаКонца>@Date) AND (b.ДатаРождения IS NULL OR b.ДатаРождения<=@Date)
          AND usable.Number IS NOT NULL
          AND (@Id IS NOT NULL OR b.Кличка LIKE @Search OR b.БИК LIKE @Search OR b.КорСчет LIKE @Search
               OR b.SWIFT LIKE @Search OR s.Склад LIKE @Search OR s.IBAN LIKE @Search OR card.КраткоеНазваниеРус LIKE @Search)
        """;
    internal const string PaymentAccounts = """
        SELECT TOP(100) s.КодСклада Id,s.КодХранителя Bank,s.КодРаспорядителя Manager,s.КодРесурса Currency,
            b.КодТерритории Country,usable.Number,s.Филиал Branch,b.БИК Bic,b.КорСчет Clearing,b.SWIFT Swift,
            COALESCE(NULLIF(card.КраткоеНазваниеРус,''),b.Кличка) Name,card.КраткоеНазваниеЛат Latin,
            b.Кличка+' · '+usable.Number+ISNULL(' · '+NULLIF(s.Филиал,''),'') Title
        """+" "+PaymentAccountJoin+" AND (@Id IS NULL OR s.КодСклада=@Id) ORDER BY b.Кличка,s.Склад,s.КодСклада";
    internal const string PaymentBanks = """
        SELECT DISTINCT TOP(100) b.КодЛица Id,b.КодТерритории Country,b.БИК Bic,b.КорСчет Clearing,b.SWIFT Swift,
            COALESCE(NULLIF(card.КраткоеНазваниеРус,''),b.Кличка) Name,card.КраткоеНазваниеЛат Latin,
            b.Кличка+ISNULL(' · '+NULLIF(b.БИК,''),'')+ISNULL(' · '+NULLIF(b.SWIFT,''),'') Title
        """+" "+PaymentAccountJoin+" AND (@Id IS NULL OR b.КодЛица=@Id) ORDER BY Title,Id";

    internal const string PaymentRelatedRoutes = """
        SELECT DISTINCT t.КодТипаДокумента Kind,t.ТипДокумента Title,t.URL Address,l.КодПоляДокумента Field,
            l.ТипСвязи Mode,l.ЗапретИзмененияОснования Blocked
        FROM dbo.vwДокументы d JOIN dbo.СвязиТиповДокументов l ON d.КодТипаДокумента=l.КодТипаДокументаОснования
        JOIN dbo.ТипыДокументов t ON t.КодТипаДокумента=l.КодТипаДокументаВытекающего
        WHERE d.КодДокумента=@id AND d.КодТипаДокумента=@type AND l.ВыводитьСписокВОсновании=1
          AND t.НаличиеФормы>=1 AND l.ТипСвязи IN (11,12,21,22)
        ORDER BY Kind,Field
        """;
    internal const string PaymentRelatedRows = """
        SELECT d.КодДокумента Id,d.КодТипаДокумента Kind,d.НомерДокумента Title,d.ДатаДокумента Stamp,
               v.Money1 Amount,c.КодКлассификатораБукв Name,
               ISNULL((SELECT MAX(CONVERT(int,s.ТипПодписи))+1 FROM dbo.ПодписиДокументов s
                    WHERE s.КодДокумента=d.КодДокумента AND s.КодИзображенияДокумента IS NULL
                    AND s.КодПодписиДокумента>0),0) Manager
        FROM dbo.vwСвязиДокументов l JOIN dbo.vwДокументы a ON a.КодДокумента=l.КодДокументаОснования
        LEFT JOIN dbo.vwДокументы d ON d.КодДокумента=l.КодДокументаВытекающего
        LEFT JOIN dbo.vwДокументыДанные v ON v.КодДокумента=d.КодДокумента
        LEFT JOIN Справочники.dbo.Валюты c ON c.КодВалюты=v.КодРесурса1
        WHERE a.КодДокумента=@id AND a.КодТипаДокумента=@type AND l.КодПоляДокумента=@field
            AND (d.КодТипаДокумента=@kind OR d.КодДокумента IS NULL)
        ORDER BY d.ДатаДокумента,d.КодДокумента
        """;
    internal const string PaymentRate = """
        SELECT TOP(1) CAST(c.Курс AS decimal(28,10))/NULLIF(c.Единиц,0)
        FROM Справочники.dbo.КурсыВалют c JOIN Справочники.dbo.Валюты v ON v.КодВалюты=c.КодВалюты
        WHERE v.КодКлассификатораБукв=@code AND c.ДатаКурса<=@date AND
          ((v.ТипЦБРФ=0 AND Инвентаризация.dbo.fn_РабочиеДни(c.ДатаКурса,@date,188)=0)
            OR (v.ТипЦБРФ=1 AND @date<DATEADD(day,-1,DATEADD(month,1,DATEADD(day,1,c.ДатаКурса)))))
        ORDER BY c.ДатаКурса DESC,c.КодКурсаВалюты DESC
        """;
    internal const string PaymentBasisFacts = """
        SELECT h.КодДокумента Id,h.КодТипаДокумента Kind,h.ДатаДокумента Stamp,h.НомерДокумента Number,
            h.НазваниеДокумента Title,v.КодДокумента Body,v.Int1 Mode,v.Flag1 Units,v.Text100_3 Formula,
            v.КодЛица1 FirstParty,v.КодЛица2 SecondParty,v.КодСклада1 FirstAccount,v.КодСклада2 SecondAccount,
            v.КодРесурса1 Currency,v.Money1 Amount,v.КодСотрудника1 Curator,v.КодСтатьиБюджета Budget,
            v.Дата2 Starts,v.Дата3 Ends
        FROM dbo.vwДокументы h LEFT JOIN dbo.vwДокументыДанные v ON h.КодДокумента=v.КодДокумента
        WHERE h.КодДокумента IN @ids
        """;
    internal const string PaymentEdges = """
        SELECT l.КодДокументаОснования Parent,l.КодДокументаВытекающего Child,l.КодПоляДокумента Field
        FROM dbo.vwСвязиДокументов l
        WHERE (l.КодДокументаОснования IN @ids OR l.КодДокументаВытекающего IN @ids)
          AND l.КодПоляДокумента IN (119,1196,417,1201,1504,1579,1635,584,707,1353,585,708,1360,791,1145,677)
        """;
    internal const string PaymentAdvance = """
        SELECT TOP(2) d.КодДокумента FROM dbo.vwДокументы d
        JOIN dbo.vwДокументыДанные v ON v.КодДокумента=d.КодДокумента
        JOIN dbo.vwПозицииСчетовНаПредоплату x ON x.КодДокумента=d.КодДокумента
        WHERE d.КодТипаДокумента=2283 AND v.КодЛица1=@recipient AND v.КодЛица2=@payer AND v.КодРесурса1=@currency
        GROUP BY d.КодДокумента HAVING SUM(x.Всего)=@amount
        """;
    internal const string PaymentFinanceRole = """
        SELECT COUNT(*) FROM dbo.fn_ТекущиеРоли() r WHERE r.КодРоли=15 AND r.КодЛица IN (0,@first,@second)
           AND EXISTS(SELECT 1 FROM dbo.Сотрудники WHERE КодСотрудника=@actor AND SID=SUSER_SID())
        """;
    internal const string PaymentPrevious = """
        SELECT l.КодДокументаОснования FROM dbo.vwСвязиДокументов l
        JOIN (SELECT TOP(1) WITH TIES h.КодДокумента FROM dbo.vwДокументы h
            JOIN dbo.vwДокументыДанные v ON h.КодДокумента=v.КодДокумента
            WHERE h.КодТипаДокумента=@type AND v.КодЛица1=@payer AND v.КодЛица2=@recipient AND h.ДатаДокумента<=@date
            ORDER BY h.ДатаДокумента DESC) x ON l.КодДокументаВытекающего=x.КодДокумента
        WHERE l.КодПоляДокумента=@field
        """;

    internal const string PaymentPersonKind = """
        SELECT ТипЛица FROM Справочники.dbo.vwЛица WHERE КодЛица=@id AND Справочники.dbo.fn_Лица_УровеньДоступа(@id)>0
        """;

    internal const string PaymentMemoAllowed = """
        SELECT COUNT(*) FROM dbo.vwДокументы d WITH (UPDLOCK,HOLDLOCK)
        JOIN dbo.vwДокументыДанные v ON v.КодДокумента=d.КодДокумента
        JOIN dbo.СвязиТиповДокументов l ON l.КодТипаДокументаОснования=d.КодТипаДокумента
        WHERE d.КодДокумента=@basis AND d.КодТипаДокумента=@kind AND d.ДатаДокумента<=@date
          AND l.КодТипаДокументаВытекающего=@type AND l.КодПоляДокумента=@field
          AND l.ЗапретИзмененияОснования=0 AND l.ВыводитьСписокВОсновании=1
          AND (@kind<>2329 OR @id=0)
          AND (@kind=2329 OR EXISTS (SELECT 1 FROM dbo.ПодписиДокументов s
              WHERE s.КодДокумента=@basis AND s.КодИзображенияДокумента IS NULL
                AND s.КодПодписиДокумента>0 AND s.ТипПодписи=1))
          AND (l.ТипСвязи IN (12,22) OR l.ТипСвязи IN (11,21) AND @id=0 AND NOT EXISTS (
              SELECT 1 FROM dbo.vwСвязиДокументов x WITH (UPDLOCK,HOLDLOCK)
              WHERE x.КодДокументаОснования=@basis AND x.КодПоляДокумента=@field))
          AND (@id=0 OR NOT EXISTS(SELECT 1 FROM dbo.ПодписиДокументов WHERE КодДокумента=@id AND КодПодписиДокумента>0)
              AND NOT EXISTS(SELECT 1 FROM dbo.vwСвязиДокументов x WITH (UPDLOCK,HOLDLOCK)
                  WHERE x.КодДокументаВытекающего=@id AND (x.КодДокументаОснования=@basis
                    OR l.ТипСвязи=12 AND x.КодПоляДокумента=@field)
                     OR x.КодДокументаОснования=@id AND x.КодДокументаВытекающего=@basis))
        """;

    internal const string SzRoute = """
        SELECT DISTINCT t.КодТипаДокумента Kind,t.URL Title,l.КодПоляДокумента Id,l.ТипСвязи Manager
        FROM dbo.СвязиТиповДокументов l JOIN dbo.ТипыДокументов t ON t.КодТипаДокумента=l.КодТипаДокументаВытекающего
        JOIN dbo.vwДокументы d ON d.КодТипаДокумента=l.КодТипаДокументаОснования
        WHERE d.КодДокумента=@Manager AND d.КодТипаДокумента=@Other AND l.ВыводитьСписокВОсновании=1
          AND l.ТипСвязи IN (11,12,21,22) AND t.НаличиеФормы>=1 AND t.КодТипаДокумента=@Kind
        """;

    // Связь видна, но тип и сумма дочернего документа недоступны. Идентификатор не возвращаем.
    private const string SzUnreadableChild = """
        EXISTS (SELECT 1 FROM dbo.vwДокументы parent
            JOIN dbo.vwСвязиДокументов relation ON relation.КодДокументаОснования=parent.КодДокумента
            LEFT JOIN dbo.vwДокументы child ON child.КодДокумента=relation.КодДокументаВытекающего
            WHERE parent.КодДокумента=@Manager AND child.КодДокумента IS NULL)
        """;

    internal const string SzLinked = """
        SELECT d.КодДокумента Id,d.КодТипаДокумента Kind, d.НомерДокумента Title,d.ДатаДокумента Stamp,v.Money1 Amount,
           v.КодЛица1 Bank,v.КодЛица2 Other,v.КодРесурса1 Currency,
           CASE WHEN v.КодРесурса1=@Currency THEN 1
                WHEN @Other=2295 OR v.КодРесурса1 IS NULL OR @Currency IS NULL THEN NULL
                WHEN @Kind=2066 AND v.КодРесурса1=183 AND @Conversion=2 THEN @FixedRate
                WHEN @Kind=2066 AND v.КодРесурса1=183 AND @Conversion IN (0,1) AND v.Дата2 IS NOT NULL THEN
                    Справочники.dbo.fn_MoneyConverter(@Currency,183,1,DATEADD(day,-@Conversion,v.Дата2),4)
                WHEN @Kind<>2066 AND @Conversion IS NOT NULL THEN v.Decimal1 END Fraction,
           ISNULL((SELECT MAX(CONVERT(int,s.ТипПодписи))+1 FROM dbo.ПодписиДокументов s
              WHERE s.КодДокумента=d.КодДокумента AND s.КодИзображенияДокумента IS NULL AND s.КодПодписиДокумента>0),0) Manager,
           CASE WHEN v.КодДокумента IS NULL THEN 1 ELSE 0 END MissingBody
        FROM dbo.vwДокументы d JOIN dbo.ТипыДокументов t ON d.КодТипаДокумента=t.КодТипаДокумента
        JOIN dbo.ТипыДокументов root ON root.КодТипаДокумента=@Kind AND t.L>=root.L AND t.R<=root.R
        LEFT JOIN dbo.vwДокументыДанные v ON d.КодДокумента=v.КодДокумента
        WHERE EXISTS(SELECT 1 FROM dbo.vwСвязиДокументов x JOIN dbo.vwДокументы b ON b.КодДокумента=x.КодДокументаОснования
            WHERE x.КодДокументаВытекающего=d.КодДокумента AND b.КодДокумента=@Manager AND b.КодТипаДокумента=@Other)
        UNION ALL
        SELECT 0,0,NULL,NULL,NULL,NULL,NULL,NULL,NULL,0,1 WHERE
        """ + " " + SzUnreadableChild + " ORDER BY Stamp DESC,Id DESC";

    internal const string SzCandidates = """
        SELECT TOP (60) d.КодДокумента Id,d.НомерДокумента+' '+d.НазваниеДокумента Title,d.КодТипаДокумента Kind
        FROM dbo.vwДокументы d WHERE d.КодТипаДокумента=@Kind AND d.ДатаДокумента>=@Date
          AND (@Id IS NULL OR d.КодДокумента=@Id) AND (@Id IS NOT NULL OR d.НомерДокумента LIKE @Search)
          AND EXISTS (SELECT 1 FROM dbo.vwДокументы b WHERE b.КодДокумента=@Manager AND b.КодТипаДокумента=@Other)
          AND NOT EXISTS(SELECT 1 FROM dbo.ПодписиДокументов s WHERE s.КодДокумента=d.КодДокумента AND s.КодПодписиДокумента>0)
          AND NOT EXISTS(SELECT 1 FROM dbo.vwСвязиДокументов x
             WHERE x.КодДокументаОснования=@Manager AND x.КодДокументаВытекающего=d.КодДокумента
                OR x.КодДокументаОснования=d.КодДокумента AND x.КодДокументаВытекающего=@Manager)
        ORDER BY d.ДатаДокумента DESC,d.КодДокумента DESC
        """;

    internal const string SzMaterials = """
        SELECT DISTINCT p.КодПозицииЗаявокМТР Id,p.КодДокумента Manager,
           p.Наименование+' · '+ISNULL(p.ТехническиеХарактеристики,'')+' · '+ISNULL(p.ЦельПриобретения,'') Title,
           p.Количество Amount
        FROM dbo.vwПозицииЗаявокМТР p JOIN dbo.vwДокументы d ON d.КодДокумента=p.КодДокумента
        JOIN dbo.vwСвязиДокументов r ON r.КодДокументаОснования=p.КодДокумента
        JOIN dbo.vwДокументы bill ON bill.КодДокумента=r.КодДокументаВытекающего
        JOIN dbo.vwСвязиДокументов b ON b.КодДокументаОснования=bill.КодДокумента
        JOIN dbo.vwДокументы sz ON sz.КодДокумента=b.КодДокументаВытекающего
        WHERE sz.КодДокумента=@Manager AND sz.КодТипаДокумента=2294 AND
          (NOT EXISTS(SELECT 1 FROM dbo.vwПозицииЗаявокМТРСвязи s WHERE s.КодПозицииЗаявокМТР=p.КодПозицииЗаявокМТР)
           OR EXISTS(SELECT 1 FROM dbo.vwПозицииЗаявокМТРСвязи s WHERE s.КодПозицииЗаявокМТР=p.КодПозицииЗаявокМТР
                    AND s.КодДокументаОснованияОплаты=bill.КодДокумента))
        ORDER BY p.КодДокумента,p.КодПозицииЗаявокМТР
        """;

    internal const string SzRate = """
        SELECT @Currency Id,dbo.fn_MoneyConverter(@Currency,183,1,@Date,4) Fraction,
               CASE WHEN @Principal IS NOT NULL THEN dbo.fn_MoneyConverter(@Currency,183,@Principal,@Date,2) END Amount
        """;

    internal const string SzNewAccount = """
        SELECT COUNT(*) FROM dbo.vwЛица p JOIN dbo.ПунктыМенюЛиц m ON m.ТипЛица=p.ТипЛица
        WHERE p.КодЛица=@Recipient AND m.КодПунктаМенюЛиц IN (19,20)
          AND CASE WHEN p.Проверено=1 THEN m.MinДоступ_Проверено ELSE m.MinДоступ_НеПроверено END
              <=dbo.fn_Лица_УровеньДоступа(p.КодЛица)
        """;

    // Номер и IBAN независимы. В Stores отсутствие обоих может обозначаться штатной заглушкой.
    private const string SzPaymentNumber = $"""
        CROSS APPLY (SELECT COALESCE(
            NULLIF(NULLIF(NULLIF(LTRIM(RTRIM(s.IBAN)),''),'-'),'{Stores.StoreRules.UnknownNumber}'),
            NULLIF(NULLIF(NULLIF(LTRIM(RTRIM(s.Склад)),''),'-'),'{Stores.StoreRules.UnknownNumber}')) AS Number) usable
        """;

    internal const string SzBanks = $"""
        SELECT DISTINCT TOP (100) b.КодЛица Id,b.Кличка Title,b.Кличка Name,b.КодТерритории Country,
           b.ИНН Inn,b.БИК Bic,b.КорСчет Clearing,b.SWIFT Swift,
           card.КраткоеНазваниеЛат Latin,card.АдресЮридическийЛат Address,card.АдресЮридический LocalAddress
        FROM dbo.vwЛица b JOIN dbo.vwСклады s ON s.КодХранителя=b.КодЛица
        JOIN dbo.vwЛица m ON m.КодЛица=s.КодРаспорядителя
        {SzPaymentNumber}
        OUTER APPLY (SELECT TOP 1 КраткоеНазваниеЛат,АдресЮридическийЛат,АдресЮридический FROM dbo.vwКарточкиЮрЛиц y
             WHERE y.КодЛица=b.КодЛица AND y.От<=@Date AND (y.До IS NULL OR @Date<y.До)
             ORDER BY y.От DESC,y.КодКарточкиЮрЛица DESC) card
        WHERE (@Manager IS NULL OR s.КодРаспорядителя=@Manager) AND s.КодРесурса=@Currency AND s.КодТипаСклада<11
          AND (@Kind IS NULL OR s.КодТипаСклада=@Kind)
          AND (@BankArea=0 OR @BankArea=1 AND b.КодТерритории=188 OR @BankArea=-1 AND b.КодТерритории>0 AND b.КодТерритории<>188)
          AND (@Intermediary=0 OR @BankArea<>1 OR m.КодТерритории>0 AND m.КодТерритории<>188)
          AND (@Id IS NULL OR b.КодЛица=@Id) AND (@Id IS NOT NULL OR b.Кличка LIKE @Search OR b.БИК LIKE @Search
               OR b.КорСчет LIKE @Search OR b.ИНН LIKE @Search OR b.SWIFT LIKE @Search OR card.КраткоеНазваниеЛат LIKE @Search)
          AND (s.От IS NULL OR s.От<=@Date) AND (s.До IS NULL OR @Date<s.До)
          AND (b.ДатаКонца IS NULL OR b.ДатаКонца>@Date) AND (b.ДатаРождения IS NULL OR b.ДатаРождения<=@Date)
          AND usable.Number IS NOT NULL
          AND dbo.fn_Лица_УровеньДоступа(b.КодЛица)>0 AND dbo.fn_Лица_УровеньДоступа(m.КодЛица)>0
        ORDER BY b.Кличка,b.КодЛица
        """;

    internal const string SzPeople = """
        SELECT TOP (60) p.КодЛица Id, p.Кличка + ISNULL(' · ' + NULLIF(ИНН,''),'') + ISNULL(' / '+NULLIF(card.КПП,''),'') Title,
            КодТерритории Country, Проверено Verified,КодБизнесПроекта Manager,
            card.КраткоеНазваниеЛат Latin,card.АдресЮридическийЛат Address,card.АдресЮридический LocalAddress,
            p.Кличка Name,p.ИНН Inn,card.КПП Kpp,p.БИК Bic,p.КорСчет Clearing,p.SWIFT Swift
        FROM dbo.vwЛица p
        OUTER APPLY (SELECT TOP 1 КПП,КраткоеНазваниеЛат,АдресЮридическийЛат,АдресЮридический FROM dbo.vwКарточкиЮрЛиц y
             WHERE y.КодЛица=p.КодЛица AND y.От<=@Date AND (y.До IS NULL OR @Date<y.До)
             ORDER BY y.От DESC,y.КодКарточкиЮрЛица DESC) card
        WHERE (@Id IS NULL OR КодЛица=@Id) AND (@Id IS NOT NULL OR Кличка LIKE @Search OR ИНН LIKE @Search OR card.КраткоеНазваниеЛат LIKE @Search)
          AND (ДатаРождения IS NULL OR ДатаРождения<=@Date) AND (ДатаКонца IS NULL OR ДатаКонца>@Date)
          AND dbo.fn_Лица_УровеньДоступа(КодЛица)>0
          AND (@Payer=0 OR КодБизнесПроекта>0) AND (@Government=0 OR ГосОрганизация=1)
        ORDER BY Кличка,КодЛица
        """;

    // Только проверка принадлежности второго звена. Срок и доступность первого счёта проверяются отдельно.
    internal const string SzAccountBank = """
        SELECT s.КодСклада Id,s.КодХранителя Bank FROM dbo.vwСклады s
        JOIN dbo.vwЛица b ON b.КодЛица=s.КодХранителя
        JOIN dbo.vwЛица m ON m.КодЛица=s.КодРаспорядителя
        WHERE s.КодСклада=@Id AND s.КодРаспорядителя=@Manager AND s.КодРесурса=@Currency AND s.КодТипаСклада=@Kind
          AND (@BankArea=0 OR @BankArea=-1 AND b.КодТерритории>0 AND b.КодТерритории<>188)
          AND dbo.fn_Лица_УровеньДоступа(b.КодЛица)>0 AND dbo.fn_Лица_УровеньДоступа(m.КодЛица)>0
        """;

    // При отказе подбора по распорядителю проверяем только факт несовпадения.
    // Данные нового распорядителя и банковские реквизиты здесь не возвращаются.
    internal const string SzAccountOwnerChanged = """
        SELECT s.КодСклада Id FROM dbo.vwСклады s
        JOIN dbo.vwЛица b ON b.КодЛица=s.КодХранителя
        JOIN dbo.vwЛица m ON m.КодЛица=s.КодРаспорядителя
        WHERE s.КодСклада=@Id AND @Manager>0 AND s.КодРаспорядителя<>@Manager
          AND dbo.fn_Лица_УровеньДоступа(b.КодЛица)>0 AND dbo.fn_Лица_УровеньДоступа(m.КодЛица)>0
        """;

    internal const string SzAccounts = $"""
        SELECT TOP (100) s.КодСклада Id, b.Кличка+' · '+usable.Number+
           ISNULL(' · '+NULLIF(s.Филиал,''),'') + ISNULL(' · '+NULLIF(b.БИК,''),'') + ISNULL(' · '+NULLIF(b.КорСчет,''),'') + ISNULL(' · '+NULLIF(b.SWIFT,''),'') Title,
           s.КодХранителя Bank, s.КодРаспорядителя Manager, s.КодРесурса Currency, b.КодТерритории Country,
           usable.Number,
           s.Филиал Branch,b.Кличка Name,b.ИНН Inn,b.БИК Bic,b.КорСчет Clearing,b.SWIFT Swift
        FROM dbo.vwСклады s JOIN dbo.vwЛица b ON s.КодХранителя=b.КодЛица
        JOIN dbo.vwЛица m ON m.КодЛица=s.КодРаспорядителя
        {SzPaymentNumber}
        WHERE (@Manager IS NULL OR s.КодРаспорядителя=@Manager) AND s.КодРесурса=@Currency AND (@Id IS NULL OR s.КодСклада=@Id)
          AND (@Other IS NULL OR s.КодХранителя=@Other)
          AND (@BankArea=0 OR @BankArea=1 AND b.КодТерритории=188 OR @BankArea=-1 AND b.КодТерритории>0 AND b.КодТерритории<>188)
          AND (@Intermediary=0 OR @BankArea<>1 OR m.КодТерритории>0 AND m.КодТерритории<>188)
          AND dbo.fn_Лица_УровеньДоступа(b.КодЛица)>0 AND dbo.fn_Лица_УровеньДоступа(m.КодЛица)>0
          AND s.КодТипаСклада<11 AND (@Kind IS NULL OR s.КодТипаСклада=@Kind)
          AND (s.От IS NULL OR s.От<=@Date) AND (s.До IS NULL OR @Date<s.До)
          AND (b.ДатаКонца IS NULL OR b.ДатаКонца>@Date) AND (b.ДатаРождения IS NULL OR b.ДатаРождения<=@Date)
          AND usable.Number IS NOT NULL
          AND (@Id IS NOT NULL OR b.Кличка LIKE @Search OR b.БИК LIKE @Search OR b.КорСчет LIKE @Search OR b.SWIFT LIKE @Search
               OR s.Склад LIKE @Search OR s.IBAN LIKE @Search)
        ORDER BY b.Кличка,s.Склад,s.КодСклада
        """;

    internal const string SzCurrencies = """
        SELECT КодВалюты Id, КодКлассификатораБукв Title FROM dbo.Валюты
        WHERE (@Id IS NULL OR КодВалюты=@Id)
          AND (@Id IS NOT NULL OR КодКлассификатораБукв LIKE @Search)
        ORDER BY КодКлассификатораБукв,КодВалюты
        """;

    internal const string SzVat = """
        SELECT КодСтавкиНДС Id, СтавкаНДС Title, Величина Fraction FROM dbo.СтавкиНДС
        WHERE (@Id IS NULL OR КодСтавкиНДС=@Id)
          AND (@Id IS NOT NULL OR СтавкаНДС LIKE @Search)
          AND (ДействуетС IS NULL OR ДействуетС<=@Date) AND (ДействуетДо IS NULL OR @Date<ДействуетДо)
          AND (ISNULL(КодТерритории,0)=0 OR КодТерритории IN
              (SELECT КодТерритории FROM dbo.vwЛица WHERE КодЛица IN (@Manager,@Other)))
        ORDER BY Приоритет,КодСтавкиНДС
        """;

    internal const string SzBudget = """
        SELECT TOP (100) item.КодСтатьиБюджета Id,item.СтатьяБюджета Title
        FROM dbo.vwСтатьиБюджета item JOIN dbo.vwСтатьиБюджета root ON root.L<=item.L AND root.R>=item.R
        JOIN dbo.vwДокументыДанные d ON d.КодСтатьиБюджета=root.КодСтатьиБюджета
        WHERE d.КодДокумента=@Manager AND (@Id IS NULL OR item.КодСтатьиБюджета=@Id)
          AND (@BudgetRoot IS NULL OR root.КодСтатьиБюджета=@BudgetRoot)
          AND (@Id IS NOT NULL OR item.СтатьяБюджета LIKE @Search)
        ORDER BY item.L
        """;

    // Только для типов, явно объявивших подбор по дереву. Условие одинаково при поиске и записи.
    private const string SzBasisJoin = """
        JOIN dbo.ТипыДокументов leaf ON leaf.КодТипаДокумента=d.КодТипаДокумента
        JOIN dbo.ТипыДокументов node ON node.L<=leaf.L AND node.R>=leaf.R
        JOIN dbo.СвязиТиповДокументов l ON l.КодТипаДокументаОснования=node.КодТипаДокумента
          AND (l.РежимПоискаОснования=0 AND leaf.КодТипаДокумента=node.КодТипаДокумента
               OR l.РежимПоискаОснования=1)
          AND l.ЗапретИзмененияОснования=0

        """;

    internal const string SzCheckBasis = "SELECT COUNT(*) FROM dbo.vwДокументы d " + SzBasisJoin + """
        WHERE d.КодДокумента=@Basis AND d.КодТипаДокумента=@BasisType
          AND l.КодТипаДокументаВытекающего=@Type
          AND (l.КодПоляДокумента=@Field OR @Field IS NULL AND @BasisType=2070
               AND l.КодПоляДокумента=CASE @Type WHEN 2294 THEN 74 WHEN 2327 THEN 550 WHEN 2295 THEN 176 END)
        """;

    internal const string SzPassports = """
        SELECT DISTINCT TOP (2) d.КодДокумента Id,d.КодТипаДокумента Kind,d.НомерДокумента Title
        FROM dbo.vwДокументы a
        JOIN dbo.vwСвязиДокументов x ON x.КодДокументаОснования=a.КодДокумента
        JOIN dbo.vwДокументы d ON d.КодДокумента=x.КодДокументаВытекающего
        WHERE a.КодДокумента=@Manager AND d.КодТипаДокумента=2166 AND (@Id IS NULL OR d.КодДокумента=@Id)
        ORDER BY d.КодДокумента
        """;

    internal const string SzBasis = """
        SELECT TOP (60) d.КодДокумента Id,d.КодТипаДокумента Kind,d.НомерДокумента Number,v.Int7 Special,
               ISNULL(d.НомерДокумента,'')+' '+ISNULL(d.НазваниеДокумента,'') Title,v.Money1 Amount,
               CASE WHEN @Manager IN (63,549,175,451,463,783) OR d.КодТипаДокумента=2324 THEN v.КодРесурса2 ELSE v.КодРесурса1 END Currency,
               CASE WHEN v.КодДокумента IS NULL AND (leaf.НаличиеФормы>=1 OR @Manager IN (63,549,175)) THEN 1 ELSE 0 END MissingBody,
               CASE WHEN @Manager IN (63,549,175,451,463,783) AND v.Int1=1 THEN 1 ELSE 0 END ByApplication,
               origin.ContractId AgreementId,
               CASE WHEN d.КодТипаДокумента IN (2078,2145,2176) AND cv.КодСотрудника1>0 THEN
                    CASE WHEN EXISTS (SELECT 1 FROM dbo.ПодписиДокументов s
                        WHERE s.КодДокумента=d.КодДокумента AND s.КодИзображенияДокумента IS NULL AND s.КодПодписиДокумента>0
                          AND (s.КодСотрудника=cv.КодСотрудника1 OR s.КодСотрудникаЗА=cv.КодСотрудника1))
                    THEN 1 ELSE 0 END END CuratorSigned,
               v.КодСклада1 Bank,v.Дата2 Starts,v.Дата3 Ends,v.КодСтатьиБюджета SpecialBudget,
               v.КодЛица1 Manager,v.КодЛица2 Other,p.КодТерритории Country,d.ДатаДокумента Stamp
        FROM dbo.vwДокументы d LEFT JOIN dbo.vwДокументыДанные v ON d.КодДокумента=v.КодДокумента
        LEFT JOIN Справочники.dbo.vwЛица p ON p.КодЛица=v.КодЛица1
        OUTER APPLY (SELECT CASE WHEN COUNT(*)=1 THEN MAX(a.КодДокумента) END ContractId
            FROM dbo.vwСвязиДокументов x LEFT JOIN dbo.vwДокументы a ON a.КодДокумента=x.КодДокументаОснования
            WHERE x.КодДокументаВытекающего=d.КодДокумента AND x.КодПоляДокумента=CASE d.КодТипаДокумента
                WHEN 2078 THEN 584 WHEN 2145 THEN 707 WHEN 2176 THEN 1353 WHEN 2283 THEN 119 WHEN 2324 THEN 677
                WHEN 2070 THEN 442 WHEN 2071 THEN 1146 WHEN 2284 THEN 1196 END) origin
        LEFT JOIN dbo.vwДокументыДанные cv ON cv.КодДокумента=origin.ContractId
        """ + " " + SzBasisJoin + """
        WHERE (@Id IS NULL OR d.КодДокумента=@Id)
          AND (@Id IS NOT NULL OR d.НомерДокумента LIKE @Search OR d.НазваниеДокумента LIKE @Search)
          AND l.КодТипаДокументаВытекающего=@Other AND l.КодПоляДокумента=@Manager
          AND (@Manager NOT IN (50,492) OR
              d.ДатаДокумента<=@Date
              AND (@PaymentPayer IS NULL OR @PaymentPayer IN(v.КодЛица1,v.КодЛица3))
              AND (@PaymentRecipient IS NULL OR @PaymentRecipient IN(v.КодЛица2,v.КодЛица4))
              AND (@PaymentAgreement IS NULL OR EXISTS(
                  SELECT 1 FROM dbo.vwСвязиДокументов a WHERE a.КодДокументаВытекающего=d.КодДокумента
                      AND a.КодДокументаОснования=@PaymentAgreement AND a.КодПоляДокумента IN (63,549,175))))
          AND (@Manager NOT IN (452,490,786) OR @PaymentAgreement IS NULL OR origin.ContractId=@PaymentAgreement)
        ORDER BY d.ДатаДокумента DESC,d.КодДокумента DESC
        """;

    internal const string SzFee = """
        SELECT DISTINCT s.СуммаАбонентскойПлаты Amount
        FROM dbo.vwДокументыДоговораОказанияУслуг s
        JOIN dbo.vwДокументы d ON d.КодДокумента=s.КодДокументаДоговораОказанияУслуг
        WHERE d.КодДокумента=@Manager AND s.СуммаАбонентскойПлаты>0
        """;

    internal const string SzAdvances = """
        SELECT DISTINCT d.КодДокумента Id,d.КодТипаДокумента Kind,v.Money1 Amount,v.КодРесурса1 Currency
        FROM dbo.vwДокументы c JOIN dbo.vwСвязиДокументов x ON x.КодДокументаОснования=c.КодДокумента
        JOIN dbo.vwДокументы d ON d.КодДокумента=x.КодДокументаВытекающего
        LEFT JOIN dbo.vwДокументыДанные v ON v.КодДокумента=d.КодДокумента
        WHERE c.КодДокумента=@Manager AND d.ДатаДокумента<@Date AND d.КодТипаДокумента IN (2066,2259)
          AND EXISTS (SELECT 1 FROM dbo.ПодписиДокументов s WHERE s.КодДокумента=d.КодДокумента
            AND s.КодПодписиДокумента>0 AND s.КодИзображенияДокумента IS NULL AND s.ТипПодписи=1)
          AND NOT EXISTS (SELECT 1 FROM dbo.vwСвязиДокументов l WHERE l.КодДокументаОснования=@Other
            AND l.КодДокументаВытекающего=d.КодДокумента)
          AND NOT EXISTS (SELECT 1 FROM dbo.vwСвязиДокументов y LEFT JOIN dbo.vwДокументы b
            ON b.КодДокумента=y.КодДокументаОснования WHERE y.КодДокументаВытекающего=d.КодДокумента
            AND (b.КодТипаДокумента IN (2078,2145,2176,2283,2284) OR b.КодДокумента IS NULL))
        UNION ALL
        SELECT 0,0,NULL,NULL WHERE
        """ + " " + SzUnreadableChild;

    internal const string SzCashFlow = """
        SELECT DISTINCT ISNULL(d.КодДокумента,0) Id,d.КодТипаДокумента Kind,v.Money1 Amount,v.КодРесурса1 Currency,
            edge.ParentId Other,edge.Marker Special,CASE WHEN v.КодДокумента IS NULL THEN 1 ELSE 0 END MissingBody
        FROM (
            SELECT k.КодДокумента DocId,0 ParentId,0 Marker FROM dbo.vwДокументы k WHERE k.КодДокумента IN @Members
            UNION ALL
            SELECT n.КодДокумента,k.КодДокумента,
                CASE WHEN k.КодТипаДокумента IN (2078,2145,2176) AND n.КодТипаДокумента IN (2283,2284)
                    THEN 1 ELSE 0 END
            FROM dbo.vwДокументы k
            JOIN dbo.vwСвязиДокументов x ON k.КодДокумента IN (x.КодДокументаОснования,x.КодДокументаВытекающего)
            LEFT JOIN dbo.vwДокументы n ON n.КодДокумента=CASE WHEN k.КодДокумента=x.КодДокументаОснования
                THEN x.КодДокументаВытекающего ELSE x.КодДокументаОснования END
            WHERE k.КодДокумента IN @Members AND (
                k.КодТипаДокумента IN (2283,2284,2078,2145,2176) AND k.КодДокумента=x.КодДокументаОснования
                    AND (n.КодДокумента IS NULL OR n.КодТипаДокумента IN (2066,2259))
                OR k.КодТипаДокумента IN (2066,2259) AND k.КодДокумента=x.КодДокументаВытекающего
                    AND (n.КодДокумента IS NULL OR n.КодТипаДокумента IN (2283,2284,2078,2145,2176))
                OR k.КодТипаДокумента IN (2078,2145,2176) AND n.КодТипаДокумента IN (2283,2284))
        ) edge LEFT JOIN dbo.vwДокументы d ON d.КодДокумента=edge.DocId
        LEFT JOIN dbo.vwДокументыДанные v ON v.КодДокумента=d.КодДокумента
        WHERE d.КодДокумента IS NULL OR d.КодТипаДокумента IN (2283,2284,2078,2145,2176) OR
          (d.КодТипаДокумента IN (2066,2259) AND EXISTS
            (SELECT 1 FROM dbo.ПодписиДокументов s WHERE s.КодДокумента=d.КодДокумента AND s.КодПодписиДокумента>0
               AND s.КодИзображенияДокумента IS NULL AND s.ТипПодписи=1)
           AND NOT EXISTS (SELECT 1 FROM dbo.vwСвязиДокументов l WHERE l.КодДокументаОснования=@Other
               AND l.КодДокументаВытекающего=d.КодДокумента))
        """;

    internal const string SzSchedule = """
        SELECT s.ДеньМесяцаПолученияДокументов Receipt,s.ДеньМесяцаОплатыПоДоговору Payment,
               s.СуммаАбонентскойПлаты Amount,ISNULL(s.ШаблонОписанияСлужебкиНаОплату,'') Description
        FROM dbo.ДокументыДоговораОказанияУслуг s
        JOIN dbo.vwДокументы d ON d.КодДокумента=s.КодДокументаДоговораОказанияУслуг
        JOIN dbo.vwДокументыДанные v ON v.КодДокумента=d.КодДокумента
        WHERE d.КодДокумента=@Contract AND s.КодТипаДокументаОснованияАвтооплаты=@Kind
        """;

    internal const string SzContractLines = """
        SELECT x.КодПозицииДоговора Id,x.Сумма Amount,CAST(x.СтавкаНДС AS decimal(19,8)) Fraction
        FROM dbo.vwПозицииДоговоров x JOIN dbo.vwДокументы d ON x.КодДокумента=d.КодДокумента
        WHERE d.КодДокумента=@Manager ORDER BY x.КодПозицииДоговора
        """;

    internal const string SzPriorCommercial = """
        SELECT TOP 1 d.КодДокумента Id,d.ДатаДокумента Stamp
        FROM dbo.vwДокументы d JOIN dbo.vwДокументыДанные v ON d.КодДокумента=v.КодДокумента
        JOIN dbo.vwДокументыДанные c ON c.КодДокумента=@Manager
        WHERE d.КодТипаДокумента=@Other AND d.КодДокумента<>@Id
          AND v.КодЛица3=c.КодЛица2 AND v.КодЛица4=c.КодЛица1
          AND EXISTS (SELECT 1 FROM dbo.vwСвязиДокументов x WHERE x.КодДокументаВытекающего=d.КодДокумента
             AND x.КодДокументаОснования=c.КодДокумента AND x.КодПоляДокумента=@Kind)
        ORDER BY d.ДатаДокумента DESC,d.КодДокумента DESC
        """;

    internal const string SzPrevious = """
        SELECT TOP 1 d.КодДокумента FROM dbo.vwДокументы d JOIN dbo.vwДокументыДанные v ON d.КодДокумента=v.КодДокумента
        WHERE d.КодТипаДокумента=2329 AND v.КодЛица1=@Payer AND d.КодДокумента<>@Id AND v.Дата2<=@Date
        ORDER BY v.Дата2 DESC,d.КодДокумента DESC
        """;

    // Имена принадлежат только двум проверенным адаптерам. Входные значения передаются параметрами.
    internal static string SzRows(bool vat,string operation) => AllocationRows(vat,operation,false);

    internal static string AllocationRows(bool vat,string operation,bool payment)
    {
        var table=payment ? (vat?"dbo.vwПозицииОплат":"dbo.vwПозицииОплатПоБюджету") :
            vat?"dbo.vwПозицииСлужебокНаОплату":"dbo.vwПозицииСлужебокПоБюджету";
        var pk=payment ? (vat?"КодПозицииОплат":"КодПозицииОплатПоБюджету") :
            vat?"КодПозицииСлужебокНаОплату":"КодПозицииСлужебокПоБюджету";
        var item=vat?"КодСтавкиНДС":"КодСтатьиБюджета";
        var scope=$"КодДокумента=@Owner AND {pk}=@Id AND Изменено=@Stamp";
        var tax=vat?"СуммаНДС":"CAST(NULL AS money)";
        return operation switch
        {
            "read"=>$"SELECT {pk} Id, Изменено Stamp, {item} Item, Сумма Amount, {tax} Tax FROM {table} WHERE КодДокумента=@Owner ORDER BY Порядок,{pk}",
            "delete"=>$"DELETE FROM {table} WHERE {scope}; SELECT @@ROWCOUNT;",
            "update"=>$"UPDATE {table} SET {item}=@Item,Сумма=@Amount,Порядок=COALESCE(@Position,Порядок){(vat?",СуммаНДС=@Tax":"")} WHERE {scope}; SELECT @@ROWCOUNT;",
            "last"=>$"SELECT ISNULL(MAX(Порядок),0) FROM {table} WITH (UPDLOCK,HOLDLOCK) WHERE КодДокумента=@Owner",
            "insert"=>$"DECLARE @keys TABLE (Id int); INSERT INTO {table} (КодДокумента,{item},Сумма,Порядок{(vat?",СуммаНДС":"")}) OUTPUT inserted.{pk} INTO @keys VALUES (@Owner,@Item,@Amount,@Position{(vat?",@Tax":"")}); SELECT Id FROM @keys;",
            _=>throw new ArgumentOutOfRangeException(nameof(operation))
        };
    }

    /// <summary>Возможные результаты создания исследования. Совпадение имени само по себе не доказывает авторство.</summary>
    internal const string MedicalInsertCandidates = """
        SELECT КодМедицинскогоАнализа FROM dbo.МедицинскиеАнализы
        WHERE НазваниеАнализа=@Name AND КодТипаМедицинскогоАнализа=@TestTypeId
        ORDER BY КодМедицинскогоАнализа
        """;

    /// <summary>Доступный снимок мест хранения, DS_person.</summary>
    public const string ResidenceTree = """
        SELECT КодМестаХранения Id, МестоХранения Name, -- ключ и подпись
               Parent, L, R, Изменено Stamp, -- положение и версия узла
               CONVERT(nvarchar(12),КодМестаХранения)+N' '+МестоХранения QuickText -- поиск
        FROM dbo.МестаХранения WHERE @Actor>0
        """;

    /// <summary>Условие построено серверным фильтром ClayTree, значения передаются отдельно.</summary>
    internal static string ResidenceMatches(string predicate) =>
        $"SELECT places.*, CASE WHEN ({predicate}) THEN 1 ELSE 0 END Matched FROM ({ResidenceTree}) places ORDER BY L";

    /// <summary>Одна команда над текущим снимком. Интервалы обслуживают триггеры справочника.</summary>
    internal static string ResidenceChange(Tree.ResidenceAction action)
    {
        var command = action switch
        {
            Tree.ResidenceAction.Rename => "UPDATE dbo.МестаХранения SET МестоХранения=@Name WHERE КодМестаХранения=@Id;",
            Tree.ResidenceAction.Child or Tree.ResidenceAction.Copy => """
                INSERT dbo.МестаХранения (МестоХранения,Parent) VALUES (@Name,@Destination);
                SET @Result=CONVERT(int,SCOPE_IDENTITY());
                """,
            Tree.ResidenceAction.Delete => """
                IF EXISTS(SELECT 1 FROM dbo.МестаХранения WITH (HOLDLOCK) WHERE Parent=@Id)
                    RAISERROR(N'Сначала перенесите дочерние места.',16,1);
                DELETE dbo.МестаХранения WHERE КодМестаХранения=@Id;
                """,
            Tree.ResidenceAction.Reparent => "UPDATE dbo.МестаХранения SET Parent=@Destination WHERE КодМестаХранения=@Id;",
            Tree.ResidenceAction.Reorder => "UPDATE dbo.МестаХранения SET L=@TargetL WHERE КодМестаХранения=@Id;",
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };
        return $"""
            SET XACT_ABORT ON;
            SET NOCOUNT ON;
            BEGIN TRY
                BEGIN TRANSACTION;
                DECLARE @Result int;
                SET @Result=@Id;
                IF @Actor<=0 OR NOT EXISTS (
                    SELECT 1 FROM dbo.МестаХранения WITH (UPDLOCK,HOLDLOCK)
                    WHERE КодМестаХранения=@Id AND L=@L AND R=@R AND МестоХранения=@OldName
                    AND ISNULL(Parent,0)=ISNULL(@Parent,0) AND Изменено=@Stamp)
                    RAISERROR(N'Узел изменился. Обновите дерево.',16,1);
                IF @Target IS NOT NULL AND NOT EXISTS (
                    SELECT 1 FROM dbo.МестаХранения WITH (UPDLOCK,HOLDLOCK)
                    WHERE КодМестаХранения=@Target AND L=@TargetL AND R=@TargetR
                      AND L NOT BETWEEN @L AND @R AND Изменено=@TargetStamp)
                    RAISERROR(N'Изменилась целевая ветвь.',16,1);
                {command}
                IF @Result IS NULL OR (@Deleting=1 AND EXISTS (
                    SELECT 1 FROM dbo.МестаХранения WHERE КодМестаХранения=@Id))
                    OR (@Deleting=0 AND NOT EXISTS (
                    SELECT 1 FROM dbo.МестаХранения s LEFT JOIN dbo.МестаХранения p ON p.КодМестаХранения=s.Parent
                    WHERE s.КодМестаХранения=@Result AND s.МестоХранения=@Name
                      AND ISNULL(s.Parent,0)=ISNULL(@Destination,0) AND s.R>s.L
                      AND (s.Parent IS NULL OR (p.L<s.L AND p.R>s.R))
                      AND (@Sorting=0 OR EXISTS (SELECT 1 FROM dbo.МестаХранения t
                           WHERE t.КодМестаХранения=@Target AND t.Parent=s.Parent
                           AND ((@L<@TargetL AND s.L>t.R) OR (@L>@TargetL AND s.R<t.L))))))
                    RAISERROR(N'Порядок не подтверждён.',16,1);
                IF EXISTS (SELECT 1 FROM dbo.МестаХранения s OUTER APPLY
                    (SELECT TOP 1 a.КодМестаХранения Id FROM dbo.МестаХранения a
                     WHERE a.L<s.L AND a.R>s.R ORDER BY a.L DESC) nearest
                    WHERE s.L>=s.R OR ISNULL(nearest.Id,0)<>ISNULL(s.Parent,0))
                    RAISERROR(N'Изменение не подтверждено.',16,1);
                IF EXISTS (SELECT boundary FROM (
                    SELECT L AS boundary FROM dbo.МестаХранения UNION ALL SELECT R FROM dbo.МестаХранения
                    ) bounds GROUP BY boundary HAVING COUNT(*)>1)
                    RAISERROR(N'Нарушен порядок ветвей.',16,1);
                COMMIT TRANSACTION;
                SELECT @Result;
            END TRY
            BEGIN CATCH
                IF @@TRANCOUNT>0 ROLLBACK TRANSACTION;
                DECLARE @message nvarchar(2048), @number int;
                SELECT @message=ERROR_MESSAGE(), @number=ERROR_NUMBER();
                IF @number IN (229,230)
                    RAISERROR(N'[SQL %d] %s',16,1,@number,@message);
                ELSE
                    RAISERROR(N'%s',16,1,@message);
            END CATCH
            """;
    }

    /// <summary>Разрешённые серверные правила дерева. Текст из каталога не выполняется.</summary>
    internal static string ResidenceCondition(Tree.ResidencePredicate predicate) => predicate switch
    {
        Tree.ResidencePredicate.Branch => "R > L + 1",
        Tree.ResidencePredicate.Leaf => "R = L + 1",
        _ => throw new FormatException("Неизвестный вид условия.")
    };

    /// <summary>Подпись и тип хранятся в общем каталоге Инвентаризации.</summary>
    internal const string ResidenceChoices = SELECT_StoreQueryChoices;

    /// <summary>Путь доступного узла.</summary>
    internal const string ResidenceCaption = """
        SELECT dbo.fn_Tree_МестаХранения_FullPath(@Id,1) -- полный путь
        FROM dbo.МестаХранения WHERE КодМестаХранения=@Id AND @Actor>0
        """;

    /// <summary>Нормализация V3 на DS_user.</summary>
    internal const string ResidencePattern = """
        DECLARE @v nvarchar(max)
        SET @v=LTRIM(RTRIM(dbo.fn_ReplaceKeySymbols(dbo.fn_SplitWords(@Text))))
        WHILE CHARINDEX('  ',@v)>0 SET @v=REPLACE(@v,'  ',' ')
        SELECT N'%'+REPLACE(@v,' ',N'% ')+N'%' -- шаблон
        """;

    /// <summary>Первые 25 мест для SOAP.</summary>
    internal const string ResidenceSearch = """
        SELECT TOP (25) КодМестаХранения Id, МестоХранения Name -- ключ и название
        FROM dbo.МестаХранения WHERE @Actor>0 AND МестоХранения LIKE @Pattern
        ORDER BY МестоХранения, КодМестаХранения
        """;

    /// <summary>Шаблон текущего пользователя с приоритетом клиента.</summary>
    internal const string ResidenceTemplate = """
        SELECT TOP (1) Значение -- список раскрытых ветвей
        FROM dbo.vwНастройки WHERE КодНастройкиКлиента IN (0,@Clid)
          AND КодНастройкиОбщей=0 AND Параметр='ResidenceTreeTempl' AND @Actor>0
        ORDER BY КодНастройкиКлиента DESC
        """;

    /// <summary>Сохранение раскрытия через штатное представление.</summary>
    internal const string SaveResidenceTemplate = """
        INSERT dbo.vwНастройки (КодНастройкиКлиента,КодНастройкиОбщей,Параметр,Значение)
        SELECT @Clid,0,'ResidenceTreeTempl',@Value WHERE @Actor>0
        """;

    /// <summary>Повторная проверка всего выбора с исходными ограничениями.</summary>
    internal static string ResourceChoicesSql => ResourceArea + $"""
        SELECT {ResourceProjection}, CAST(1 AS bit) AS TextMatch
        FROM dbo.Ресурсы r WHERE r.КодРесурса IN @Choices AND {ResourceScopePredicate} AND {ResourcePersonPredicate}
        """;

    /// <summary>Эффективные разрешения в текущей базе. NULL и неизвестный объект запрещают изменение.</summary>
    internal const string TableAccess = """
        SELECT CONVERT(bit,ISNULL(HAS_PERMS_BY_NAME(@BrowseSource,'OBJECT','SELECT'),0)) CanBrowse,
               CONVERT(bit,ISNULL(HAS_PERMS_BY_NAME(@TableName,'OBJECT','SELECT'),0)) CanSelect,
               CONVERT(bit,ISNULL(HAS_PERMS_BY_NAME(@TableName,'OBJECT','INSERT'),0)) CanInsert,
               CONVERT(bit,ISNULL(HAS_PERMS_BY_NAME(@TableName,'OBJECT','UPDATE'),0)) CanUpdate,
               CONVERT(bit,ISNULL(HAS_PERMS_BY_NAME(@TableName,'OBJECT','DELETE'),0)) CanDelete
        """;

    /// <summary>Корни и организации проверяются пакетно до получения данных.</summary>
    private const string ProjectScope = """
        DECLARE @roots TABLE(Id int PRIMARY KEY,L int,R int);
        INSERT @roots SELECT КодБизнесПроекта,L,R FROM dbo.vwБизнесПроекты WHERE КодБизнесПроекта IN @RootIds;
        IF @@ROWCOUNT<>@RootCount OR @Actor<=0
        BEGIN RAISERROR(N'Недоступная область проектов.',16,1); RETURN; END;
        IF @OrgCount>0 AND (SELECT COUNT(*) FROM dbo.vwЛица WHERE КодЛица IN @OrgIds AND ТипЛица=1)<>@OrgCount
        BEGIN RAISERROR(N'Недоступная организация.',16,1); RETURN; END;
        """;

    /// <summary>Чтение через DS_person. Фрагмент фильтра поступает только от серверного построителя ClayTree.</summary>
    internal static string ReadProjects(BProjects.ProjectRead mode, bool audit, string? predicate)
    {
        var target = mode switch
        {
            BProjects.ProjectRead.Similar => "CHARINDEX(@Phrase,Name)>0",
            BProjects.ProjectRead.Reopen => "VisibleParent IS NULL OR VisibleParent IN @Ids OR Id IN @Ids",
            BProjects.ProjectRead.Level => "ISNULL(VisibleParent,0)=@Id",
            BProjects.ProjectRead.Selected or BProjects.ProjectRead.Path => "Id IN @Ids",
            BProjects.ProjectRead.Branch => "EXISTS (SELECT 1 FROM Nodes a WHERE a.Id=@Id AND n.L BETWEEN a.L AND a.R)",
            BProjects.ProjectRead.Parents => "(@Id=0 OR NOT EXISTS(SELECT 1 FROM Nodes a WHERE a.Id=@Id AND n.L BETWEEN a.L AND a.R))",
            BProjects.ProjectRead.Filter => string.IsNullOrWhiteSpace(predicate) ? "1=1" : predicate,
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
        var limit = mode == BProjects.ProjectRead.Filter ? "TOP (100)" : "";
        var paths = mode is BProjects.ProjectRead.Path or BProjects.ProjectRead.Filter or BProjects.ProjectRead.Similar or BProjects.ProjectRead.Reopen
            ? "OR EXISTS(SELECT 1 FROM Hits h WHERE h.L BETWEEN n.L AND n.R)" : "";
        var auditFields = audit ? ", b.Изменил ChangedBy, b.Изменено Stamp" : "";
        var table = audit ? "JOIN dbo.БизнесПроекты b ON b.КодБизнесПроекта=v.КодБизнесПроекта AND b.Закрыт=0" : "";
        return ProjectScope + $"""

            ;WITH Area AS (
                SELECT v.КодБизнесПроекта Id, v.БизнесПроект Name, v.Parent, v.L, v.R,
                    CONVERT(nvarchar(12),v.КодБизнесПроекта)+N' '+v.БизнесПроект QuickText {auditFields}
                FROM dbo.vwБизнесПроекты v {table}
                WHERE (@RootCount=0 OR EXISTS (SELECT 1 FROM @roots r WHERE v.L>=r.L AND v.R<=r.R))
                  AND (@Filter=0 OR (SELECT COUNT(*) FROM dbo.vwЛица o
                      WHERE o.ТипЛица=1 AND o.КодБизнесПроекта=v.КодБизнесПроекта AND (@OrgCount=0 OR o.КодЛица IN @OrgIds))
                      BETWEEN CASE WHEN @OrgCount=0 THEN 0 WHEN @All=1 THEN @OrgCount ELSE 1 END
                      AND CASE WHEN @OrgCount=0 THEN 0 ELSE @OrgCount END)
            ), Nodes AS (
                SELECT a.*, parentRow.Id VisibleParent
                FROM Area a LEFT JOIN Area parentRow ON parentRow.Id=a.Parent AND parentRow.L<a.L AND parentRow.R>a.R
            ), Hits AS (
                SELECT {limit} n.Id,n.L,COUNT(*) OVER() Total FROM Nodes n WHERE ({target})
                {(mode == BProjects.ProjectRead.Filter ? "ORDER BY n.L" : "")}
            )
            SELECT n.*, CAST(CASE WHEN m.Id IS NULL THEN 0 ELSE 1 END AS bit) Match, m.Total,
              CAST(CASE WHEN EXISTS (SELECT 1 FROM Nodes c WHERE c.VisibleParent=n.Id) THEN 1 ELSE 0 END AS bit) HasChildren
            FROM Nodes n LEFT JOIN Hits m ON m.Id=n.Id WHERE m.Id IS NOT NULL {paths}
            ORDER BY n.L
            """;
    }

    /// <summary>Поиск целой фразы с правилами сравнения из V4.</summary>
    internal const string ProjectQuick = """
        (CONVERT(varchar(12),Id)=@Phrase OR
         Инвентаризация.dbo.fn_ReplaceRusLat(Инвентаризация.dbo.fn_ReplaceKeySymbols(Name))
           LIKE @Prefix+REPLACE(REPLACE(REPLACE(Инвентаризация.dbo.fn_ReplaceRusLat(
            Инвентаризация.dbo.fn_ReplaceKeySymbols(@Phrase)), '[','[[]'),'%','[%]'),'_','[_]')+'%')
        """;

    /// <summary>Совместимый с ASMX поиск без ограничения количества.</summary>
    internal const string ProjectSoapSearch = """
        DECLARE @pattern varchar(100);
        SET @pattern=Инвентаризация.dbo.fn_ReplaceRusLat(Инвентаризация.dbo.fn_ReplaceKeySymbols(@Text))+'%';
        SELECT КодБизнесПроекта FROM dbo.vwБизнесПроекты
        WHERE @Actor>0 AND (COALESCE(@pattern,'')='' OR
          Инвентаризация.dbo.fn_ReplaceRusLat(Инвентаризация.dbo.fn_ReplaceKeySymbols(БизнесПроект)) LIKE @pattern)
        ORDER BY БизнесПроект,КодБизнесПроекта
        """;

    /// <summary>Состояние клиента. Пустое значение перекрывает общий профиль.</summary>
    internal const string ProjectStateRead = """
        SELECT TOP (1) ISNULL(Значение,'') FROM dbo.vwНастройки
        WHERE @Actor>0 AND Параметр='BProjectTreeState' AND КодНастройкиОбщей=0
          AND КодНастройкиКлиента IN (0,@Clid) ORDER BY КодНастройкиКлиента DESC
        """;

    /// <summary>Только личное состояние бизнес-проектов.</summary>
    internal const string ProjectStateSave = """
        INSERT dbo.vwНастройки(КодНастройкиКлиента,КодНастройкиОбщей,Параметр,Значение)
        SELECT @Clid,0,'BProjectTreeState',@Value WHERE @Actor>0
        """;

    /// <summary>Единая проверка версий и ветви под блокировками до изменения. Дерево обслуживают штатные триггеры.</summary>
    internal static string ChangeProject(BProjects.ProjectAction action)
    {
        var permission = action switch
        {
            BProjects.ProjectAction.Create or BProjects.ProjectAction.Copy => "INSERT",
            BProjects.ProjectAction.Close => "DELETE",
            _ => "UPDATE"
        };
        var command = action switch
        {
            BProjects.ProjectAction.Create or BProjects.ProjectAction.Copy => """
                INSERT dbo.БизнесПроекты(БизнесПроект,Parent) VALUES (@Name,@Parent);
                SET @Result=CONVERT(int,SCOPE_IDENTITY());
                """,
            BProjects.ProjectAction.Edit => """
                IF ISNULL(@Parent,0)=ISNULL(@OldParent,0)
                    UPDATE dbo.БизнесПроекты SET БизнесПроект=@Name WHERE КодБизнесПроекта=@Id;
                ELSE
                    UPDATE dbo.БизнесПроекты SET БизнесПроект=@Name,Parent=@Parent WHERE КодБизнесПроекта=@Id;
                """,
            BProjects.ProjectAction.Move => "UPDATE dbo.БизнесПроекты SET Parent=@Parent WHERE КодБизнесПроекта=@Id;",
            BProjects.ProjectAction.Sort => "UPDATE dbo.БизнесПроекты SET L=@TargetL WHERE КодБизнесПроекта=@Id;",
            BProjects.ProjectAction.Close => """
                IF ISNULL(HAS_PERMS_BY_NAME('dbo.БизнесПроекты','OBJECT','UPDATE'),0)<>1
                    RAISERROR(N'Недостаточно прав для закрытия.',16,1);
                DECLARE @branch TABLE(Id int PRIMARY KEY);
                INSERT @branch SELECT n.value('@id','int') FROM @Selected.nodes('/p') x(n);
                IF EXISTS(SELECT КодБизнесПроекта FROM dbo.БизнесПроекты WITH(UPDLOCK,HOLDLOCK)
                    WHERE L>=@L AND R<=@R AND Закрыт=0 EXCEPT SELECT Id FROM @branch)
                  OR EXISTS(SELECT Id FROM @branch EXCEPT SELECT КодБизнесПроекта FROM dbo.vwБизнесПроекты WHERE L>=@L AND R<=@R)
                    RAISERROR(N'Состав ветви изменился.',16,1);
                UPDATE dbo.БизнесПроекты SET Закрыт=1 WHERE L>=@L AND R<=@R AND Закрыт=0;
                IF @@ROWCOUNT<>(SELECT COUNT(*) FROM @branch) OR EXISTS
                   (SELECT Id FROM @branch EXCEPT SELECT КодБизнесПроекта FROM dbo.БизнесПроекты WHERE Закрыт=1)
                    RAISERROR(N'Закрытие не подтверждено.',16,1);
                """,
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };
        return $"""
            SET XACT_ABORT ON;
            SET NOCOUNT ON;
            BEGIN TRY
              BEGIN TRANSACTION;
              IF ISNULL(HAS_PERMS_BY_NAME('dbo.БизнесПроекты','OBJECT','{permission}'),0)<>1
                RAISERROR(N'Право на операцию отозвано.',16,1);
              DECLARE @Result int, @Selected xml, @similar xml;
              SELECT @Result=@Id, @Selected=@BranchXml, @similar=@Confirmed;
              DECLARE @visible TABLE(Id int PRIMARY KEY,L int,R int);
              INSERT @visible SELECT p.КодБизнесПроекта,p.L,p.R
              FROM dbo.БизнесПроекты p WITH(UPDLOCK,HOLDLOCK)
              JOIN dbo.vwБизнесПроекты v ON v.КодБизнесПроекта=p.КодБизнесПроекта
              WHERE @Actor>0 AND p.Закрыт=0 AND (@RootCount=0 OR EXISTS
                (SELECT 1 FROM dbo.vwБизнесПроекты r WHERE r.КодБизнесПроекта IN @RootIds AND p.L>=r.L AND p.R<=r.R));
              IF @Actor<=0 OR (SELECT COUNT(*) FROM @visible WHERE Id IN @RootIds)<>@RootCount
                OR (@Id>0 AND NOT EXISTS(SELECT 1 FROM @visible v JOIN dbo.БизнесПроекты p ON p.КодБизнесПроекта=v.Id
                  WHERE v.Id=@Id AND v.L=@L AND v.R=@R AND p.Изменено=@Stamp AND ISNULL(p.Parent,0)=ISNULL(@OldParent,0)
                    AND p.БизнесПроект=@Original))
                OR (@Target>0 AND NOT EXISTS(SELECT 1 FROM @visible v JOIN dbo.БизнесПроекты p ON p.КодБизнесПроекта=v.Id
                    WHERE v.Id=@Target AND v.L=@TargetL AND v.R=@TargetR AND p.Изменено=@TargetStamp))
                OR (@RootCount>0 AND @ChangingParent=1 AND (@Parent IS NULL OR @Id IN @RootIds))
                OR (@ChangingParent=1 AND @Id>0 AND @Creating=0 AND @TargetL BETWEEN @L AND @R)
                RAISERROR(N'Изменились данные или область доступа. Обновите дерево.',16,1);
              IF @CheckName=1 AND (NULLIF(LTRIM(RTRIM(@Name)),'') IS NULL OR
                  CONVERT(nvarchar(100),CONVERT(varchar(50),@Name)) COLLATE Latin1_General_BIN2<>@Name COLLATE Latin1_General_BIN2)
                RAISERROR(N'Проверьте длину и кодировку названия.',16,1);
              IF @CheckName=1 AND EXISTS(SELECT v.Id FROM @visible v JOIN dbo.БизнесПроекты p ON p.КодБизнесПроекта=v.Id
                    WHERE (@Creating=1 OR v.Id<>@Id) AND CHARINDEX(@Name,p.БизнесПроект)>0
                    EXCEPT SELECT n.value('@id','int') FROM @similar.nodes('/p') x(n))
                RAISERROR(N'Обновите список похожих проектов.',16,1);
              IF @Sorting=1 AND @DropId IS NOT NULL AND NOT EXISTS(
                  SELECT 1 FROM @visible v JOIN dbo.БизнесПроекты p ON p.КодБизнесПроекта=v.Id
                  WHERE v.Id=@DropId AND v.L=@DropL AND v.R=@DropR AND p.Изменено=@DropStamp
                  AND ISNULL(p.Parent,0)=ISNULL(@OldParent,0))
                  RAISERROR(N'Изменилась цель перестановки.',16,1);
              IF @Sorting=1 AND NOT EXISTS(SELECT 1 FROM dbo.БизнесПроекты t
                   WHERE t.КодБизнесПроекта=@Target AND ISNULL(t.Parent,0)=ISNULL(@OldParent,0))
                 RAISERROR(N'Изменилась группа соседних проектов.',16,1);
              {command}
              IF @Result IS NULL OR (@Closing=0 AND NOT EXISTS(
                  SELECT 1 FROM dbo.БизнесПроекты p LEFT JOIN dbo.БизнесПроекты a ON a.КодБизнесПроекта=p.Parent
                  WHERE p.КодБизнесПроекта=@Result AND p.Закрыт=0 AND p.БизнесПроект=@Name
                   AND ISNULL(p.Parent,0)=ISNULL(@Parent,0) AND p.R>p.L
                   AND (p.Parent IS NULL OR (a.L<p.L AND a.R>p.R))
                   AND (@Sorting=0 OR p.L<>@L AND EXISTS (SELECT 1 FROM dbo.БизнесПроекты t
                     WHERE t.КодБизнесПроекта=@Target AND
                        ((@L<@TargetL AND p.L>t.R) OR (@L>@TargetL AND p.R<t.L))))))
                RAISERROR(N'Результат операции не подтверждён.',16,1);
              IF @Sorting=1 AND @DropId IS NOT NULL AND NOT EXISTS(
                  SELECT 1 FROM dbo.БизнесПроекты s CROSS JOIN dbo.БизнесПроекты t
                  WHERE s.КодБизнесПроекта=@Id AND t.КодБизнесПроекта=@DropId AND s.R-s.L=@R-@L
                    AND ISNULL(t.Parent,0)=ISNULL(@OldParent,0)
                    AND ((@After=1 AND s.L>t.R) OR (@After=0 AND s.R<t.L))
                    AND NOT EXISTS(SELECT 1 FROM dbo.БизнесПроекты x WHERE x.Закрыт=0
                      AND ISNULL(x.Parent,0)=ISNULL(@OldParent,0)
                      AND ((x.L>s.R AND x.R<t.L) OR (x.L>t.R AND x.R<s.L))))
                  RAISERROR(N'Позиция относительно цели не подтверждена.',16,1);
              IF @Closing=0 AND EXISTS (
                  SELECT 1 FROM dbo.БизнесПроекты s OUTER APPLY
                    (SELECT TOP 1 p.КодБизнесПроекта Id FROM dbo.БизнесПроекты p
                     WHERE p.L<s.L AND p.R>s.R ORDER BY p.L DESC) nearest
                  WHERE s.КодБизнесПроекта=@Result AND ISNULL(nearest.Id,0)<>ISNULL(s.Parent,0))
                  RAISERROR(N'Непосредственный родитель проекта не подтверждён.',16,1);
              IF @Closing=0 AND EXISTS (SELECT 1 FROM dbo.БизнесПроекты c
                    JOIN dbo.БизнесПроекты a ON a.КодБизнесПроекта=c.Parent
                    WHERE c.Закрыт=0 AND (c.L<=a.L OR c.R>=a.R OR c.L>=c.R))
                RAISERROR(N'Нарушена вложенность проектов.',16,1);
              COMMIT TRANSACTION;
              SELECT @Result;
            END TRY
            BEGIN CATCH
              IF @@TRANCOUNT>0 ROLLBACK TRANSACTION;
              DECLARE @message nvarchar(2048);
              SET @message=ERROR_MESSAGE();
              RAISERROR(N'%s',16,1,@message);
            END CATCH
            """;
    }

    /// <summary>Область одной ветви статей проверяется до чтения, без расширения при неверном корне.</summary>
    private const string BudgetLineScope = """
        DECLARE @budgetRoot TABLE(Id int PRIMARY KEY,L int,R int);
        IF @RootId>0
        BEGIN
          INSERT @budgetRoot SELECT КодСтатьиБюджета,L,R FROM dbo.vwСтатьиБюджета WHERE КодСтатьиБюджета=@RootId;
          IF @@ROWCOUNT<>1 RAISERROR(N'Недоступная ветвь статей бюджета.',16,1);
        END;
        IF @Actor<=0 RAISERROR(N'Не определён сотрудник.',16,1);
        """;

    /// <summary>Чтение статей через DS_doc. Предикат создаёт только серверный построитель ClayTree.</summary>
    internal static string ReadBudgetLines(BudgetLines.BudgetLineRead mode, bool audit, string? predicate)
    {
        var target = mode switch
        {
            BudgetLines.BudgetLineRead.Level => "ISNULL(VisibleParent,0)=@Id",
            BudgetLines.BudgetLineRead.Selected or BudgetLines.BudgetLineRead.Path => "Id IN @Ids",
            BudgetLines.BudgetLineRead.Filter => string.IsNullOrWhiteSpace(predicate) ? "1=1" : predicate,
            BudgetLines.BudgetLineRead.Branch => "EXISTS (SELECT 1 FROM Nodes a WHERE a.Id=@Id AND n.L BETWEEN a.L AND a.R)",
            BudgetLines.BudgetLineRead.Parents => "(@Id=0 OR NOT EXISTS(SELECT 1 FROM Nodes a WHERE a.Id=@Id AND n.L BETWEEN a.L AND a.R)) AND (" + (predicate ?? "1=1") + ")",
            BudgetLines.BudgetLineRead.Reopen => "VisibleParent IS NULL OR VisibleParent IN @Ids OR Id IN @Ids",
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
        var limit = mode switch
        {
            BudgetLines.BudgetLineRead.Filter => "TOP (100)",
            BudgetLines.BudgetLineRead.Parents => "TOP (50)",
            _ => ""
        };
        var paths = mode is BudgetLines.BudgetLineRead.Path or BudgetLines.BudgetLineRead.Filter or BudgetLines.BudgetLineRead.Reopen
            ? "OR EXISTS(SELECT 1 FROM Hits h WHERE h.L BETWEEN n.L AND n.R)" : "";
        var auditFields = audit ? ", b.Изменил ChangedBy, b.Изменено ChangedAt" : "";
        var table = audit ? "JOIN dbo.vwСтатьиБюджета b ON b.КодСтатьиБюджета=v.КодСтатьиБюджета" : "";
        return BudgetLineScope + $"""
            ;WITH Area AS (
                SELECT v.КодСтатьиБюджета Id, v.СтатьяБюджета Name, v.Parent, v.L, v.R,
                    CONVERT(nvarchar(12),v.КодСтатьиБюджета)+N' '+v.СтатьяБюджета QuickText {auditFields}
                FROM dbo.vwСтатьиБюджета v {table}
                WHERE (@RootId=0 OR EXISTS (SELECT 1 FROM @budgetRoot r WHERE v.L>=r.L AND v.R<=r.R))
            ), Nodes AS (
                SELECT a.*, parentRow.Id VisibleParent
                FROM Area a LEFT JOIN Area parentRow ON parentRow.Id=a.Parent AND parentRow.L<a.L AND parentRow.R>a.R
            ), Hits AS (
                SELECT {limit} n.Id,n.L,COUNT(*) OVER() Total FROM Nodes n WHERE ({target})
                {(mode is BudgetLines.BudgetLineRead.Filter or BudgetLines.BudgetLineRead.Parents ? "ORDER BY n.L" : "")}
            )
            SELECT n.*, CAST(CASE WHEN m.Id IS NULL THEN 0 ELSE 1 END AS bit) Match, m.Total,
              CAST(CASE WHEN EXISTS (SELECT 1 FROM Nodes c WHERE c.VisibleParent=n.Id) THEN 1 ELSE 0 END AS bit) HasChildren
            FROM Nodes n LEFT JOIN Hits m ON m.Id=n.Id WHERE m.Id IS NOT NULL {paths}
            ORDER BY n.L
            """;
    }

    /// <summary>Быстрый поиск по точному коду или названию с литеральными масками.</summary>
    internal const string BudgetLineQuick = """
        (CONVERT(varchar(12),Id)=@Phrase OR Name LIKE @Prefix+
          REPLACE(REPLACE(REPLACE(@Phrase,'[','[[]'),'%','[%]'),'_','[_]')+'%' ESCAPE '\')
        """;

    /// <summary>Изменение статьи под проверкой исходных снимков; nested-set обслуживают триггеры.</summary>
    internal static string ChangeBudgetLine(BudgetLines.BudgetLineAction action)
    {
        var permission = action switch
        {
            BudgetLines.BudgetLineAction.Create or BudgetLines.BudgetLineAction.Copy => "INSERT",
            BudgetLines.BudgetLineAction.Delete => "DELETE",
            _ => "UPDATE"
        };
        const string permissionObject = "dbo.vwСтатьиБюджета";
        var command = action switch
        {
            BudgetLines.BudgetLineAction.Create or BudgetLines.BudgetLineAction.Copy => """
                INSERT dbo.vwСтатьиБюджета(СтатьяБюджета,Parent) VALUES (@Name,@Parent);
                SET @Result=CONVERT(int,@@IDENTITY);
                """,
            BudgetLines.BudgetLineAction.Edit => """
                IF ISNULL(@Parent,0)=ISNULL(@OldParent,0)
                    UPDATE dbo.vwСтатьиБюджета SET СтатьяБюджета=@Name WHERE КодСтатьиБюджета=@Id;
                ELSE
                BEGIN
                    UPDATE dbo.vwСтатьиБюджета SET Parent=@Parent WHERE КодСтатьиБюджета=@Id;
                    UPDATE dbo.vwСтатьиБюджета SET СтатьяБюджета=@Name WHERE КодСтатьиБюджета=@Id;
                END
                """,
            BudgetLines.BudgetLineAction.Move => "UPDATE dbo.vwСтатьиБюджета SET Parent=@Parent WHERE КодСтатьиБюджета=@Id;",
            BudgetLines.BudgetLineAction.Reorder => """
                IF @UseNextPosition=1
                    UPDATE dbo.vwСтатьиБюджета SET L=@PositionL WHERE КодСтатьиБюджета=@Id;
                ELSE IF @AppendAfterEnd=1
                BEGIN
                    UPDATE dbo.vwСтатьиБюджета SET Parent=@DropId WHERE КодСтатьиБюджета=@Id;
                    UPDATE dbo.vwСтатьиБюджета SET Parent=@OldParent WHERE КодСтатьиБюджета=@Id;
                END
                ELSE IF @After=1
                BEGIN
                    UPDATE dbo.vwСтатьиБюджета SET L=@DropL WHERE КодСтатьиБюджета=@Id;
                    UPDATE dbo.vwСтатьиБюджета SET L=@PositionL WHERE КодСтатьиБюджета=@DropId;
                END
                ELSE
                    UPDATE dbo.vwСтатьиБюджета SET L=@PositionL WHERE КодСтатьиБюджета=@Id;
                """,
            BudgetLines.BudgetLineAction.Delete => "DELETE dbo.vwСтатьиБюджета WHERE КодСтатьиБюджета=@Id;",
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };
        return $"""
            SET XACT_ABORT ON;
            SET NOCOUNT ON;
            BEGIN TRY
              BEGIN TRANSACTION;
              IF ISNULL(HAS_PERMS_BY_NAME('{permissionObject}','OBJECT','{permission}'),0)<>1
                RAISERROR(N'Право на операцию отозвано.',16,1);
              DECLARE @Result int=@Id;
              DECLARE @visible TABLE(Id int PRIMARY KEY,L int,R int);
              INSERT @visible SELECT v.КодСтатьиБюджета,v.L,v.R
              FROM dbo.vwСтатьиБюджета p WITH(UPDLOCK,HOLDLOCK)
              JOIN dbo.vwСтатьиБюджета v ON v.КодСтатьиБюджета=p.КодСтатьиБюджета
              WHERE @Actor>0 AND (@RootId=0 OR EXISTS
                (SELECT 1 FROM dbo.vwСтатьиБюджета r WHERE r.КодСтатьиБюджета=@RootId AND v.L>=r.L AND v.R<=r.R));
              IF @Actor<=0 OR (@RootId>0 AND NOT EXISTS(SELECT 1 FROM @visible WHERE Id=@RootId))
                OR (@Id>0 AND NOT EXISTS(SELECT 1 FROM @visible v JOIN dbo.vwСтатьиБюджета p ON p.КодСтатьиБюджета=v.Id
                  WHERE v.Id=@Id AND v.L=@L AND v.R=@R AND ISNULL(p.Изменено,'19000101')=ISNULL(@Stamp,'19000101')
                    AND ISNULL(p.Parent,0)=ISNULL(@OldParent,0) AND p.СтатьяБюджета=@Original))
                OR (@Target>0 AND NOT EXISTS(SELECT 1 FROM @visible v JOIN dbo.vwСтатьиБюджета p ON p.КодСтатьиБюджета=v.Id
                    WHERE v.Id=@Target AND v.L=@TargetL AND v.R=@TargetR AND ISNULL(p.Изменено,'19000101')=ISNULL(@TargetStamp,'19000101')))
                OR (@RootId>0 AND @ChangingParent=1 AND (@Parent IS NULL OR @Id=@RootId))
                OR (@ChangingParent=1 AND @Id>0 AND @Creating=0 AND @TargetL BETWEEN @L AND @R)
                RAISERROR(N'Изменились данные или область доступа. Обновите дерево.',16,1);
              IF @CheckName=1 AND (NULLIF(LTRIM(RTRIM(@Name)),'') IS NULL OR LEN(@Name)>50)
                RAISERROR(N'Проверьте название статьи.',16,1);
              IF @CheckName=1 AND EXISTS(SELECT v.Id FROM @visible v JOIN dbo.vwСтатьиБюджета p ON p.КодСтатьиБюджета=v.Id
                    WHERE (@Creating=1 OR v.Id<>@Id) AND p.СтатьяБюджета=@Name
                      AND ISNULL(p.Parent,0)=ISNULL(@Parent,0))
                RAISERROR(N'У этого родителя уже есть статья с таким названием.',16,1);
              IF @Sorting=1 AND (@DropId IS NULL OR NOT EXISTS(
                  SELECT 1 FROM @visible v JOIN dbo.vwСтатьиБюджета p ON p.КодСтатьиБюджета=v.Id
                  WHERE v.Id=@DropId AND v.L=@DropL AND v.R=@DropR AND ISNULL(p.Изменено,'19000101')=ISNULL(@DropStamp,'19000101')
                  AND ISNULL(p.Parent,0)=ISNULL(@OldParent,0)))
                  RAISERROR(N'Изменилась цель перестановки.',16,1);
              IF @Sorting=1 AND NOT EXISTS(SELECT 1 FROM dbo.vwСтатьиБюджета t
                   WHERE t.КодСтатьиБюджета=@Target AND ISNULL(t.Parent,0)=ISNULL(@OldParent,0))
                 RAISERROR(N'Изменилась группа соседних статей.',16,1);
              {command}
              IF @Result IS NULL OR (@Deleting=0 AND NOT EXISTS(
                  SELECT 1 FROM dbo.vwСтатьиБюджета p LEFT JOIN dbo.vwСтатьиБюджета a ON a.КодСтатьиБюджета=p.Parent
                  WHERE p.КодСтатьиБюджета=@Result AND p.СтатьяБюджета=@Name
                   AND ISNULL(p.Parent,0)=ISNULL(@Parent,0) AND p.R>p.L
                   AND (p.Parent IS NULL OR (a.L<p.L AND a.R>p.R))))
                RAISERROR(N'Результат операции не подтверждён.',16,1);
              IF @Deleting=1 AND EXISTS(SELECT 1 FROM dbo.vwСтатьиБюджета WHERE КодСтатьиБюджета=@Result)
                RAISERROR(N'Удаление не подтверждено.',16,1);
              IF @Sorting=1 AND NOT EXISTS(
                  SELECT 1 FROM dbo.vwСтатьиБюджета s CROSS JOIN dbo.vwСтатьиБюджета t
                  WHERE s.КодСтатьиБюджета=@Id AND t.КодСтатьиБюджета=@DropId AND s.R-s.L=@R-@L
                    AND ISNULL(t.Parent,0)=ISNULL(@OldParent,0)
                    AND ((@After=1 AND s.L>t.R) OR (@After=0 AND s.R<t.L))
                    AND NOT EXISTS(SELECT 1 FROM dbo.vwСтатьиБюджета x
                      WHERE ISNULL(x.Parent,0)=ISNULL(@OldParent,0)
                      AND ((x.L>s.R AND x.R<t.L) OR (x.L>t.R AND x.R<s.L))))
                  RAISERROR(N'Позиция относительно цели не подтверждена.',16,1);
              IF @Deleting=0 AND EXISTS (
                  SELECT 1 FROM dbo.vwСтатьиБюджета s OUTER APPLY
                    (SELECT TOP 1 p.КодСтатьиБюджета Id FROM dbo.vwСтатьиБюджета p
                     WHERE p.L<s.L AND p.R>s.R ORDER BY p.L DESC) nearest
                  WHERE s.КодСтатьиБюджета=@Result AND ISNULL(nearest.Id,0)<>ISNULL(s.Parent,0))
                  RAISERROR(N'Непосредственный родитель статьи не подтверждён.',16,1);
              IF @Deleting=0 AND EXISTS (SELECT 1 FROM dbo.vwСтатьиБюджета c
                    JOIN dbo.vwСтатьиБюджета a ON a.КодСтатьиБюджета=c.Parent
                    WHERE c.L<=a.L OR c.R>=a.R OR c.L>=c.R)
                  RAISERROR(N'Нарушена вложенность статей.',16,1);
              COMMIT TRANSACTION;
              SELECT @Result;
            END TRY
            BEGIN CATCH
              IF @@TRANCOUNT>0 ROLLBACK TRANSACTION;
              DECLARE @message nvarchar(2048);
              SET @message=ERROR_MESSAGE();
              RAISERROR(N'%s',16,1,@message);
            END CATCH
            """;
    }

    /// <summary>Копирование всех потомков корня одной транзакцией с картой старых и новых кодов.</summary>
    internal const string CopyBudgetLineDescendants = """
        SET XACT_ABORT ON;
        SET NOCOUNT ON;
        BEGIN TRY
          BEGIN TRANSACTION;
          IF ISNULL(HAS_PERMS_BY_NAME('dbo.vwСтатьиБюджета','OBJECT','INSERT'),0)<>1
            RAISERROR(N'Право на копирование отозвано.',16,1);
          DECLARE @sourceRow TABLE(Id int,L int,R int,Parent int NULL);
          DECLARE @targetRow TABLE(Id int,L int,R int,Parent int NULL);
          INSERT @sourceRow SELECT КодСтатьиБюджета,L,R,Parent FROM dbo.vwСтатьиБюджета WITH(UPDLOCK,HOLDLOCK) WHERE КодСтатьиБюджета=@Source;
          INSERT @targetRow SELECT КодСтатьиБюджета,L,R,Parent FROM dbo.vwСтатьиБюджета WITH(UPDLOCK,HOLDLOCK) WHERE КодСтатьиБюджета=@Target;
          IF @Actor<=0 OR @Source=@Target
            OR NOT EXISTS(SELECT 1 FROM @sourceRow WHERE Id=@Source AND Parent IS NULL AND L=@SourceL AND R=@SourceR AND R-L>1)
            OR NOT EXISTS(SELECT 1 FROM @targetRow WHERE Id=@Target AND Parent IS NULL AND L=@TargetL AND R=@TargetR AND R-L=1)
            RAISERROR(N'Источник или пустой корень назначения изменился.',16,1);
          DECLARE @SnapshotXml xml=@Snapshot;
          DECLARE @input TABLE(OldId int PRIMARY KEY,OldParent int,Name nvarchar(50),L int);
          INSERT @input SELECT n.value('@id','int'),n.value('@p','int'),n.value('@name','nvarchar(50)'),n.value('@l','int')
            FROM @SnapshotXml.nodes('/n') x(n);
          IF (SELECT COUNT(*) FROM @input)=0 OR
            (SELECT COUNT(*) FROM @input)<>(SELECT COUNT(*) FROM dbo.vwСтатьиБюджета WHERE L>@SourceL AND R<@SourceR)
            OR EXISTS(SELECT OldId,OldParent,Name,L FROM @input
              EXCEPT SELECT КодСтатьиБюджета,Parent,СтатьяБюджета,L FROM dbo.vwСтатьиБюджета WHERE L>@SourceL AND R<@SourceR)
            RAISERROR(N'Состав исходной ветви изменился.',16,1);
          DECLARE @map TABLE(OldId int PRIMARY KEY,NewId int,OldParent int,L int);
          INSERT @map VALUES(@Source,@Target,NULL,@SourceL);
          WHILE EXISTS(SELECT 1 FROM @input i WHERE NOT EXISTS(SELECT 1 FROM @map m WHERE m.OldId=i.OldId))
          BEGIN
            DECLARE @old int,@parent int,@new int,@name nvarchar(50),@left int;
            SELECT TOP 1 @old=i.OldId,@parent=i.OldParent,@name=i.Name,@left=i.L FROM @input i
              JOIN @map m ON m.OldId=i.OldParent WHERE NOT EXISTS(SELECT 1 FROM @map x WHERE x.OldId=i.OldId) ORDER BY i.L;
            IF @old IS NULL RAISERROR(N'Нарушена связность копируемой ветви.',16,1);
            DECLARE @newParent int;
            SELECT @newParent=NewId FROM @map WHERE OldId=@parent;
            INSERT dbo.vwСтатьиБюджета(СтатьяБюджета,Parent) VALUES(@name,@newParent);
            SET @new=CONVERT(int,@@IDENTITY);
            IF @new IS NULL RAISERROR(N'Не получен код копии.',16,1);
            INSERT @map VALUES(@old,@new,@parent,@left);
          END;
          IF (SELECT COUNT(*) FROM @map)<>(SELECT COUNT(*) FROM @input)+1
            RAISERROR(N'Копирование не подтверждено.',16,1);
          COMMIT TRANSACTION;
          SELECT @Target;
        END TRY
        BEGIN CATCH
          IF @@TRANCOUNT>0 ROLLBACK TRANSACTION;
          DECLARE @copyMessage nvarchar(2048);
          SET @copyMessage=ERROR_MESSAGE();
          RAISERROR(N'%s',16,1,@copyMessage);
        END CATCH
        """;

    /// <summary>Алфавитная сортировка только прямых детей через штатную процедуру.</summary>
    internal const string SortBudgetLineChildren = """
        SET XACT_ABORT ON;
        SET NOCOUNT ON;
        BEGIN TRY
          BEGIN TRANSACTION;
          IF ISNULL(HAS_PERMS_BY_NAME('dbo.vwСтатьиБюджета','OBJECT','UPDATE'),0)<>1
            RAISERROR(N'Право на сортировку отозвано.',16,1);
          IF @Actor<=0 OR NOT EXISTS(SELECT 1 FROM dbo.vwСтатьиБюджета WITH(UPDLOCK,HOLDLOCK)
            WHERE КодСтатьиБюджета=@Id AND Parent IS NULL AND L=@L AND R=@R AND R>L+1
              AND ISNULL(Изменено,'19000101')=ISNULL(@Stamp,'19000101'))
            RAISERROR(N'Корень сортировки изменился.',16,1);
          EXEC sp_TreeSort @TabName=N'СтатьиБюджета',@SortColumn=N'СтатьяБюджета',
            @IDColumn=N'КодСтатьиБюджета',@SortingChildren=0,@Value=@Id;
          COMMIT TRANSACTION;
          SELECT @Id;
        END TRY
        BEGIN CATCH
          IF @@TRANCOUNT>0 ROLLBACK TRANSACTION;
          DECLARE @sortMessage nvarchar(2048);
          SET @sortMessage=ERROR_MESSAGE();
          RAISERROR(N'%s',16,1,@sortMessage);
        END CATCH
        """;

    /// <summary>Личное раскрытие дерева V3 с приоритетом настроек клиента.</summary>
    internal const string BudgetLineStateRead = """
        SELECT TOP (1) ISNULL(Значение,'') FROM dbo.vwНастройки
        WHERE @Actor>0 AND Параметр='BLineTreeTemplate' AND КодНастройкиОбщей=0
          AND КодНастройкиКлиента IN (0,@Clid) ORDER BY КодНастройкиКлиента DESC
        """;

    /// <summary>Сохранение только личного состояния BLineTreeTemplate.</summary>
    internal const string BudgetLineStateSave = """
        INSERT dbo.vwНастройки(КодНастройкиКлиента,КодНастройкиОбщей,Параметр,Значение)
        SELECT @Clid,0,'BLineTreeTemplate',@Value WHERE @Actor>0
        """;

    // DS_person. Сохраняем размер выходного varchar(50) из GetCaption.
    internal const string PersonSoapCaption = """
        SELECT CONVERT(varchar(50), Кличка) AS Value
        FROM Справочники.dbo.vwЛица
        WHERE КодЛица = @Id AND @Actor > 0
        """;

    // DS_doc. Результат принадлежит текущему контексту документов.
    internal const string PersonSoapDocument = """
        SELECT TOP (2) CONVERT(varchar(12), КодЛица) AS Value
        FROM vwНастройки WHERE @Actor > 0
        """;

    // DS_person. GetFullName требует действующей карточки, GetInfo сохраняет строку самого лица.
    internal const string PersonSoapFullName = """
        SELECT TOP (2) ISNULL(ISNULL(NULLIF(j.КраткоеНазваниеРус,''),j.КраткоеНазваниеЛат),p.Кличка) AS FullName
        FROM Справочники.dbo.vwЛица p
        LEFT JOIN Справочники.dbo.vwКарточкиЮрЛиц j ON p.КодЛица = j.КодЛица
        LEFT JOIN Справочники.dbo.vwКарточкиФизЛиц n ON p.КодЛица = n.КодЛица
        WHERE @Actor > 0 AND p.КодЛица = @Id
          AND ((j.От <= @Day AND j.До > @Day) OR (n.От <= @Day AND n.До > @Day))
        """;

    internal const string PersonSoapType = """
        SELECT ISNULL(CONVERT(int,ТипЛица),-1) FROM Справочники.dbo.vwЛица
        WHERE @Actor > 0 AND КодЛица = @Id
        """;

    internal const string PersonSoapInn = """
        SELECT CONVERT(varchar(50),ISNULL(ИНН,'-1')) FROM Справочники.dbo.vwЛица
        WHERE @Actor > 0 AND КодЛица = @Id
        """;

    internal const string PersonSoapInfo = """
        SELECT TOP (2) ISNULL(ISNULL(NULLIF(j.КраткоеНазваниеРус,''),j.КраткоеНазваниеЛат),p.Кличка) AS FullName,
            p.ИНН AS Inn, p.КорСчет AS CorAccount, p.БИК AS Bik,
            CONVERT(varchar(20),ISNULL(p.КодБизнесПроекта,'')) AS BProject,
            ISNULL(CASE WHEN p.ТипЛица = 1 THEN j.КПП ELSE n.КПП END,'') AS Kpp,
            ISNULL(CASE WHEN p.ТипЛица = 1 THEN ISNULL(NULLIF(j.АдресЮридический,''),j.АдресЮридическийЛат)
                ELSE ISNULL(NULLIF(n.АдресЮридический,''),n.АдресЮридическийЛат) END,'') AS JAddress
        FROM Справочники.dbo.vwЛица p
        LEFT JOIN Справочники.dbo.vwКарточкиЮрЛиц j ON p.КодЛица = j.КодЛица AND j.От <= @Day AND j.До > @Day
        LEFT JOIN Справочники.dbo.vwКарточкиФизЛиц n ON p.КодЛица = n.КодЛица AND n.От <= @Day AND n.До > @Day
        WHERE @Actor > 0 AND p.КодЛица = @Id
        """;

    internal const string PersonSoapContacts = """
        SELECT КодТипаКонтакта AS Kind, Контакт AS Value FROM vwКонтакты
        WHERE @Actor > 0 AND КодЛица = @Id
        """;

    internal const string PersonSoapContactTypes = """
        SELECT КодТипаКонтакта AS Kind, ТипКонтакта AS Value FROM Справочники.dbo.ТипыКонтактов
        WHERE @Actor > 0
        """;

    internal const string PersonSoapRailCaption = """
        SELECT CONVERT(varchar(60), CASE WHEN @Formatted = 1
            THEN СтанцияЖД + '(' + REPLACE(STR(КодМПС,6),' ','0') + ')' ELSE СтанцияЖД END)
        FROM Справочники.dbo.СтанцииЖД WHERE @Actor > 0 AND КодМПС = @Id
        """;

    internal const string PersonSoapRail = """
        DECLARE @pattern nvarchar(max);
        IF @Code IS NULL AND @Fallback = 0
        BEGIN
            SET @pattern = LTRIM(RTRIM(Инвентаризация.dbo.fn_ReplaceKeySymbols(
                Инвентаризация.dbo.fn_SplitWords(Инвентаризация.dbo.fn_ReplaceRusLat(@Text)))));
            WHILE CHARINDEX('  ', @pattern) > 0 SET @pattern = REPLACE(@pattern, '  ', ' ');
            SET @pattern = REPLACE(' ' + @pattern, ' ', '% ') + '%';
        END;
        SELECT TOP (@Take) st.КодМПС AS Code, st.СтанцияЖД AS Station, rw.ЖелезнаяДорога AS Road
        FROM dbo.СтанцииЖД st
        INNER JOIN dbo.ЖелезныеДороги rw ON st.КодЖелезнойДороги = rw.КодЖелезнойДороги
        WHERE @Actor > 0 AND (@RailWay = -1 OR st.КодЖелезнойДороги = @RailWay)
          AND (@Limited = 0 OR st.КодМПС IN @Ids)
          AND (@Fallback = 1 OR st.КодМПС = @Code OR (@Code IS NULL AND (' ' + st.СтанцияЖДRL) LIKE @pattern))
        ORDER BY st.СтанцияЖД, rw.ЖелезнаяДорога, st.КодМПС
        """;

    internal const string PersonSoapUnion = """
        SELECT COUNT(*) FROM ТаможенныйСоюз WHERE @Actor > 0 AND КодТерритории = @Id
        """;

    internal const string PersonSoapAddress = """
        SELECT dbo.fn_Контакт(@АдресИндекс, @АдресОбласть, @АдресГород, '', @Адрес, @КодСтраны, 0)
        WHERE @Actor > 0
        """;

    // DS_Buh. Доступ к тексту и к отчёту проверяется отдельно.
    internal const string PersonDebt = """
        SELECT dbo.fn_ДебиторскаяЗадолженность(@PersonId) WHERE @Actor > 0
        """;
    internal const string PersonDebtReport = """
        SELECT CASE WHEN @Actor > 0 AND EXISTS (SELECT 1 FROM vwДебиторскаяЗадолженность
            WHERE КодЛицаКонтрагента = @PersonId) THEN 1 ELSE 0 END
        """;

    // DS_person. Справочники фильтруют строки в контексте Windows текущего сотрудника.
    private const string PersonSoapFilters = """
        @Actor > 0
        AND (@Kind IS NULL OR p.ТипЛица = @Kind)
        AND (@Verified IS NULL OR p.Проверено = @Verified)
        AND (@Project = 0 OR p.КодБизнесПроекта IS NOT NULL)
        AND (@Excluded IS NULL OR p.КодЛица <> @Excluded)
        """;

    internal const string PersonSoapSearch = """
        DECLARE @pattern nvarchar(max);
        IF @Numeric = 0
        BEGIN
            SET @pattern = LTRIM(RTRIM(Инвентаризация.dbo.fn_ReplaceKeySymbols(
                Инвентаризация.dbo.fn_SplitWords(Инвентаризация.dbo.fn_ReplaceRusLat(@Text)))));
            WHILE CHARINDEX('  ', @pattern) > 0 SET @pattern = REPLACE(@pattern, '  ', ' ');
            SET @pattern = REPLACE(' ' + @pattern, ' ', '% ') + '%';
        END;
        SELECT TOP (@Take) p.КодЛица, p.Кличка, p.ИНН
        FROM Справочники.dbo.vwЛица p
        WHERE
        """ + " " + PersonSoapFilters + """

        AND ((@Numeric = 1 AND (p.ИНН LIKE @Text + '%' OR p.КодЛица = @Code))
             OR (@Numeric = 0 AND (' ' + p.КличкаRL) LIKE @pattern))
        AND (@Area IS NULL OR ISNULL(p.КодТерритории, 0) = @Area)
        AND (@UnionOnly = 0 OR EXISTS (SELECT 1 FROM Справочники.dbo.ТаможенныйСоюз u
            WHERE u.КодТерритории = p.КодТерритории))
        AND (@ValidAt IS NULL OR EXISTS (SELECT 1 FROM Справочники.dbo.vwКарточкиЮрЛиц j
            WHERE j.КодЛица = p.КодЛица AND j.От <= @ValidAt AND j.До > @ValidAt)
            OR EXISTS (SELECT 1 FROM Справочники.dbo.vwКарточкиФизЛиц n
            WHERE n.КодЛица = p.КодЛица AND n.От <= @ValidAt AND n.До > @ValidAt))
        AND (@Link IS NULL OR (@Direction IN (0, 1) AND EXISTS (
            SELECT 1 FROM Справочники.dbo.vwСвязиЛиц l WHERE l.КодЛицаРодителя = @Link
            AND l.КодЛицаПотомка = p.КодЛица AND (@Relation IS NULL OR l.КодТипаСвязиЛиц = @Relation)))
            OR (@Direction IN (0, 2) AND EXISTS (
            SELECT 1 FROM Справочники.dbo.vwСвязиЛиц l WHERE l.КодЛицаПотомка = @Link
            AND l.КодЛицаРодителя = p.КодЛица AND (@Relation IS NULL OR l.КодТипаСвязиЛиц = @Relation))))
        AND (@Limited = 0 OR p.КодЛица IN @Ids)
        ORDER BY p.Кличка, p.КодЛица
        """;

    internal const string PersonSoapBank = """
        DECLARE @prefix nvarchar(max);
        SET @prefix = RTRIM(LTRIM(Инвентаризация.dbo.fn_ReplaceKeySymbols(
            Инвентаризация.dbo.fn_SplitWords(@Text)))) + '%';
        SELECT COUNT(*) AS Matches, CASE WHEN COUNT(*) = 1 THEN MIN(p.КодЛица) ELSE 0 END AS Id
        FROM Справочники.dbo.vwЛица p
        WHERE ((@Swift = 1 AND p.SWIFT LIKE @prefix) OR (@Swift = 0 AND p.БИК LIKE @prefix))
        AND
        """ + " " + PersonSoapFilters;

    // DS_person. Общая видимость для четырёх операций. Только первые две подписи ограничены varchar(100).
    internal const string StoreSoapRead="""
        SELECT s.КодХранителя StoreKeeper,s.КодРаспорядителя StoreManager,
               s.КодТипаСклада StoreType,s.КодРесурса StoreResource,
               CONVERT(varchar(100),s.IBAN+CASE WHEN LEN(s.IBAN)>0 AND LEN(s.Склад)>0 THEN '/' ELSE '' END+s.Склад) Caption,
               CONVERT(varchar(100),k.Кличка) KeeperCaption,
               k.КодЛица VisibleKeeper,k.Кличка KeeperName,s.Склад StoreName
        FROM dbo.vwСклады s LEFT JOIN dbo.vwЛица k ON k.КодЛица=s.КодХранителя
        WHERE s.КодСклада=@Id
        """;

    // DS_person. Сервис V4 ищет упорядоченные слова в одной строке, включая кличку хранителя.
    internal static string StoreSoapSearch(bool? active)=>StoreSoapBase+
        (active switch
        {
            true=>" AND ("+StoreSoapValidAt+")",
            false=>" AND NOT ("+StoreSoapValidAt+")",
            null=>""
        })+" ORDER BY s.КодСклада";

    private const string StoreSoapBase="""
        DECLARE @pattern nvarchar(max);
        SET @pattern=RTRIM(LTRIM(Инвентаризация.dbo.fn_ReplaceKeySymbols(Инвентаризация.dbo.fn_SplitWords(@SearchText))));
        WHILE CHARINDEX('  ',@pattern)>0 SET @pattern=REPLACE(@pattern,'  ',' ');
        SET @pattern=N'%'+REPLACE(@pattern,N' ',N'% ')+N'%';
        SELECT s.КодСклада AS Id
        FROM dbo.vwСклады s
        LEFT JOIN dbo.vwЛица k ON k.КодЛица=s.КодХранителя
        WHERE (s.Склад+' '+s.IBAN+' '+k.Кличка) LIKE @pattern
          AND (@Keeper IS NULL OR s.КодХранителя=@Keeper)
          AND (@Manager IS NULL OR s.КодРаспорядителя=@Manager)
          AND (@Resource IS NULL OR s.КодРесурса=@Resource)
          AND (@AllTypes=1 OR s.КодТипаСклада IN @Types)
          AND s.КодСклада NOT IN @Excluded
        """;

    private const string StoreSoapValidAt="""
         (s.От IS NULL OR s.От<=@D) AND (s.До IS NULL OR s.До>@D)
         AND (s.КодХранителя IS NULL OR EXISTS
             (SELECT 1 FROM dbo.fn_ДействующиеЛица(@D) keeper WHERE keeper.КодЛица=s.КодХранителя))
         AND (s.КодРаспорядителя IS NULL OR EXISTS
             (SELECT 1 FROM dbo.fn_ДействующиеЛица(@D) manager WHERE manager.КодЛица=s.КодРаспорядителя))
        """;

    internal const string StoreReferencesAllowed="""
        SELECT t.КорневойРесурс AS Root
        FROM dbo.ТипыСкладов t
        JOIN dbo.Ресурсы parent ON parent.КодРесурса=t.КорневойРесурс
        JOIN dbo.Ресурсы child ON child.КодРесурса=@Resource AND child.L>=parent.L AND child.R<=parent.R
        JOIN dbo.vwЛица manager ON manager.КодЛица=@Manager
        JOIN dbo.vwЛица keeper ON keeper.КодЛица=@Keeper
        WHERE t.КодТипаСклада=@Type
          AND (@Type NOT BETWEEN 1 AND 8 OR keeper.БИК<>'' OR keeper.SWIFT<>'')
          AND (@Department IS NULL OR EXISTS (SELECT 1 FROM dbo.vwПодразделенияЛиц
            WHERE КодЛица=@Manager AND КодПодразделенияЛица=@Department))
          AND (@Storage IS NULL OR EXISTS (SELECT 1 FROM dbo.МестаХранения WHERE КодМестаХранения=@Storage))
        """;

    private const string StoreActiveCards="""
        WITH cards AS (
          SELECT КодЛица,КраткоеНазваниеРус Ru,КраткоеНазваниеЛат En,АдресЮридический Addr,АдресЮридическийЛат AddrEn,КПП
          FROM dbo.vwКарточкиЮрЛиц WHERE ISNULL(От,'19800101')<=@Day AND ISNULL(До,'20500101')>@Day
          UNION ALL
          SELECT КодЛица,LTRIM(RTRIM(ISNULL(ФамилияРус,'')+' '+ISNULL(ИмяРус,'')+' '+ISNULL(ОтчествоРус,''))),
            LTRIM(RTRIM(ISNULL(ФамилияЛат,'')+' '+ISNULL(ИмяЛат,'')+' '+ISNULL(ОтчествоЛат,''))),
            АдресЮридический,АдресЮридическийЛат,КПП
          FROM dbo.vwКарточкиФизЛиц WHERE ISNULL(От,'19800101')<=@Day AND ISNULL(До,'20500101')>@Day
        ), visible AS (
          SELECT p.КодЛица Id,c.Ru,c.En,c.Addr,c.AddrEn,p.ИНН Inn,p.ОГРН Ogrn,c.КПП Kpp,p.БИК Bic,p.КорСчет Corr,p.SWIFT Swift
          FROM dbo.vwЛица p JOIN cards c ON c.КодЛица=p.КодЛица
          WHERE dbo.fn_Лица_УровеньДоступа(p.КодЛица)>0
            AND EXISTS(SELECT 1 FROM dbo.fn_ДействующиеЛица(@Day) a WHERE a.КодЛица=p.КодЛица)
        )
        """;
    internal const string StoreRequisitesPerson=StoreActiveCards+" SELECT * FROM visible WHERE Id=@Person";
    internal const string StoreRequisitesAccounts=StoreActiveCards+"""
         SELECT s.КодСклада Id,s.КодРаспорядителя Manager,s.КодТипаСклада Kind,s.КодРесурса Currency,
           r.РесурсРус CurrencyName,s.Склад Name,s.IBAN Iban,b.Id Bank,b.Ru,b.En,b.Addr,b.AddrEn,b.Bic,b.Corr,b.Swift
         FROM dbo.vwСклады s JOIN visible b ON b.Id=s.КодХранителя
         JOIN dbo.Ресурсы r ON r.КодРесурса=s.КодРесурса
         WHERE s.КодРаспорядителя=@Person AND EXISTS(SELECT 1 FROM visible WHERE Id=@Person)
           AND ISNULL(s.От,'19800101')<=@Day AND ISNULL(s.До,'20500101')>@Day
           AND ((s.КодТипаСклада IN(1,8) AND s.КодРесурса=183) OR s.КодТипаСклада IN(2,3))
         ORDER BY s.КодСклада
         """;
    internal const string StoreRequisitesSigners="""
        SELECT p.КодЛица Id,p.Кличка Name,CASE WHEN COUNT(*)=1 THEN MAX(l.Описание) ELSE NULL END Post
        FROM dbo.vwСвязиЛиц l JOIN dbo.vwЛица p ON p.КодЛица=l.КодЛицаПотомка
        WHERE l.КодЛицаРодителя=@Person AND l.КодТипаСвязиЛиц=1 AND l.Параметр=1
          AND l.От<=@Day AND l.До>@Day AND dbo.fn_Лица_УровеньДоступа(p.КодЛица)>0
          AND dbo.fn_Лица_УровеньДоступа(@Person)>0
        GROUP BY p.КодЛица,p.Кличка ORDER BY p.КодЛица
        """;

    internal const string StorePlanReports="""
        SELECT t.КодТипаОтчётаПоСкладам Id,t.ТипОтчётаПоСкладам Name FROM dbo.ТипыОтчётовПоСкладам t
        WHERE EXISTS(SELECT 1 FROM Инвентаризация.dbo.fn_ТекущиеРоли() x WHERE x.КодРоли IN(t.КодРоли1,t.КодРоли2))
        ORDER BY t.ТипОтчётаПоСкладам
        """;
    internal const string StorePlanRows="""
        SELECT m.КодСклада Id,m.Порядок Position,m.Склад Name,
          owner.КодЛица ManagerId,owner.Кличка Manager,keeper.КодЛица KeeperId,keeper.Кличка Keeper,
          m.Ресурс Resource,t.ТипСклада Kind,s.От [Start],DATEADD(day,-1,s.До) [End]
        FROM dbo.vwОтчётыПоСкладам m JOIN dbo.vwСклады s ON s.КодСклада=m.КодСклада
        JOIN dbo.ТипыСкладов t ON t.КодТипаСклада=s.КодТипаСклада
        LEFT JOIN dbo.vwЛица keeper ON keeper.КодЛица=s.КодХранителя
          AND dbo.fn_Лица_УровеньДоступа(keeper.КодЛица)>0
        LEFT JOIN dbo.vwЛица owner ON owner.КодЛица=s.КодРаспорядителя
          AND dbo.fn_Лица_УровеньДоступа(owner.КодЛица)>0
        WHERE m.КодТипаОтчётаПоСкладам=@Report ORDER BY m.Порядок,m.КодСклада
        """;
    internal const string StorePlanMove="""
        UPDATE dbo.vwОтчётыПоСкладам SET Порядок=@Position
        WHERE КодТипаОтчётаПоСкладам=@Report AND КодСклада=@Id AND Порядок=@Previous
        """;

    internal const string StoreWrite="sp_Лица_InsUpd_Склады";
    internal const string StoreReportList="""
        SELECT t.КодТипаОтчётаПоСкладам Id,t.ТипОтчётаПоСкладам Name,
          CONVERT(bit,CASE WHEN EXISTS(SELECT 1 FROM dbo.vwОтчётыПоСкладам m
            WHERE m.КодСклада=@Id AND m.КодТипаОтчётаПоСкладам=t.КодТипаОтчётаПоСкладам) THEN 1 ELSE 0 END) Included
        FROM dbo.ТипыОтчётовПоСкладам t
        WHERE EXISTS(SELECT 1 FROM Инвентаризация.dbo.fn_ТекущиеРоли() x
            WHERE x.КодРоли IN(t.КодРоли1,t.КодРоли2) AND x.КодЛица IN(0,@Keeper,@Manager))
          AND EXISTS(SELECT 1 FROM dbo.Ресурсы a JOIN dbo.Ресурсы b ON a.L<=b.L AND a.R>=b.R
            WHERE a.КодРесурса=t.КодРесурса AND b.КодРесурса=@Resource)
        ORDER BY t.КодТипаОтчётаПоСкладам
        """;
    internal const string StoreReportAppend="""
        INSERT dbo.vwОтчётыПоСкладам (КодТипаОтчётаПоСкладам,КодСклада,Порядок)
        SELECT @Report,@Id,ISNULL(MAX(Порядок),0)+1 FROM dbo.vwОтчётыПоСкладам WITH(UPDLOCK,HOLDLOCK)
        WHERE КодТипаОтчётаПоСкладам=@Report
        HAVING COUNT(CASE WHEN КодСклада=@Id THEN 1 END)=0
        """;
    internal const string StoreReportRemove="""
        DELETE FROM dbo.vwОтчётыПоСкладам WHERE КодТипаОтчётаПоСкладам=@Report AND КодСклада=@Id
        """;

    internal const string StoreAgreementRoles="""
        SELECT КодЛица1 [First],КодЛица2 [Second],
          CONVERT(bit,CASE WHEN COALESCE(КодЛица3,КодЛица4,КодЛица5,КодЛица6) IS NULL THEN 0 ELSE 1 END) Other
        FROM dbo.vwДокументы WHERE КодДокумента=@Id
        """;
    internal const string StoreAgreementIds="SELECT DISTINCT КодЛица FROM dbo.vwЛицаДокументов WHERE КодДокумента=@Id";
    internal const string StoreCardRead="""
        SELECT КодСклада Id, Склад Name, IBAN Iban, От [Start], DATEADD(day,-1,До) [End],
            КодТипаСклада [Type], КодМестаХранения Storage, КодРесурса Resource,
            КодХранителя Keeper, КодРаспорядителя Manager, КодПодразделенияРаспорядителя Department,
            КодДоговора Agreement, Филиал Branch, Примечание Note, Изменил Editor, Изменено Stamp
        FROM dbo.vwСклады WHERE КодСклада=@Id
        """;

    /// <summary>DS_user, личные настройки Stores и общий default.</summary>
    internal const string SELECT_StorePreferences = """
        SELECT p.Параметр AS Name, ISNULL(s.Значение,p.ЗначениеПоУмолчанию) AS Value,
               ISNULL(common.Значение,p.ЗначениеПоУмолчанию) AS Inherited
        FROM dbo.НастройкиПараметры p
        LEFT JOIN dbo.vwНастройки s ON s.Параметр=p.Параметр
          AND s.КодНастройкиКлиента IN (0,@Clid) AND s.КодНастройкиОбщей=0
        LEFT JOIN dbo.vwНастройки common ON common.Параметр=p.Параметр AND @Clid<>0
          AND common.КодНастройкиКлиента=0 AND common.КодНастройкиОбщей=0
        WHERE p.Параметр IN @Keys
        ORDER BY p.Параметр, s.КодНастройкиКлиента
        """;
    /// <summary>Одинаковые ограничения подбора и разрешения по ID. Договоры читаются только на DS_doc.</summary>
    internal static string StoreLookupSql(Stores.StoreCatalog catalog)
    {
        var source = catalog switch
        {
            Stores.StoreCatalog.Store => """
                SELECT s.КодСклада Id,s.Склад Name,s.IBAN Iban,t.Псевдоним TypeName,
                    r.РесурсРус Resource,k.Кличка Keeper,m.Кличка Manager
                FROM dbo.vwСклады s
                JOIN dbo.ТипыСкладов t ON t.КодТипаСклада=s.КодТипаСклада
                JOIN dbo.Ресурсы r ON r.КодРесурса=s.КодРесурса
                LEFT JOIN dbo.vwЛица k ON k.КодЛица=s.КодХранителя
                LEFT JOIN dbo.vwЛица m ON m.КодЛица=s.КодРаспорядителя
                WHERE ((@Manager IS NULL OR s.КодРаспорядителя=@Manager)
                    AND (@HasManagers=0 OR s.КодРаспорядителя IN @Managers)
                    OR (@AddVirtual=1 AND s.КодРаспорядителя IS NULL))
                  AND (@HasTypes=0 OR s.КодТипаСклада IN @Types)
                  AND (@Resource IS NULL OR s.КодРесурса=@Resource)
                  AND (@GroupId IS NULL OR (ABS(@GroupId)=2 AND s.КодТипаСклада>=20)
                    OR (ABS(@GroupId)=1 AND s.КодТипаСклада BETWEEN 1 AND 9)
                    OR (@GroupId<0 AND s.КодТипаСклада=-1 AND s.КодСклада<0 AND s.КодРесурса=@VirtualResource))
                  AND (@Day IS NULL OR ((s.От IS NULL OR s.От<=@Day) AND (s.До IS NULL OR s.До>@Day)
                    AND (s.КодХранителя IS NULL OR EXISTS (SELECT 1 FROM dbo.fn_ДействующиеЛица(@Day) WHERE КодЛица=s.КодХранителя))
                    AND (s.КодРаспорядителя IS NULL OR EXISTS (SELECT 1 FROM dbo.fn_ДействующиеЛица(@Day) WHERE КодЛица=s.КодРаспорядителя))))
                """,
            Stores.StoreCatalog.Type => """
                SELECT КодТипаСклада Id, ТипСклада Name, КорневойРесурс Root FROM dbo.ТипыСкладов
                WHERE (@GroupId IS NULL OR (ABS(@GroupId)=2 AND КодТипаСклада>=20)
                    OR (ABS(@GroupId)=1 AND КодТипаСклада BETWEEN 1 AND 9) OR (@GroupId<0 AND КодТипаСклада=-1))
                """,
            Stores.StoreCatalog.Resource => """
                SELECT r.КодРесурса Id,r.РесурсРус Name FROM dbo.Ресурсы r
                WHERE @NoDependency=1 OR EXISTS (SELECT 1 FROM dbo.Ресурсы a WHERE a.КодРесурса IN @Ids AND a.L<=r.L AND a.R>=r.R)
                """,
            Stores.StoreCatalog.Storage => "SELECT КодМестаХранения Id,МестоХранения Name FROM dbo.МестаХранения",
            Stores.StoreCatalog.Department => """
                SELECT КодПодразделенияЛица Id,Подразделение Name FROM dbo.vwПодразделенияЛиц WHERE @NoDependency=1 OR КодЛица IN @Ids
                """,
            Stores.StoreCatalog.Agreement => """
                SELECT d.КодДокумента Id,d.НазваниеДокумента Name FROM dbo.vwДокументы d
                WHERE EXISTS (SELECT 1 FROM dbo.ТипыДокументов c
                    LEFT JOIN dbo.ТипыДокументов p ON p.КодТипаДокумента=c.Parent
                    JOIN dbo.ТипыДокументов t ON t.L>=ISNULL(p.L,c.L) AND t.R<=ISNULL(p.R,c.R)
                    WHERE c.КодТипаДокумента IN @Kinds AND t.КодТипаДокумента=d.КодТипаДокумента)
                  AND (@NoDependency=1 OR (SELECT COUNT(DISTINCT x.КодЛица) FROM dbo.vwЛицаДокументов x
                    WHERE x.КодДокумента=d.КодДокумента AND x.КодЛица IN @Ids)>=@Required)
                """,
            _ => throw new ArgumentOutOfRangeException(nameof(catalog))
        };
        var store = catalog == Stores.StoreCatalog.Store;
        return "SELECT TOP (@Take) q.* FROM (" + source + ") q WHERE (@Id IS NULL OR q.Id=@Id) " +
            "AND q.Id NOT IN @Selected AND (@Search='' OR q.Name LIKE @Search ESCAPE '~'" +
            (store ? " OR q.Iban LIKE @Search ESCAPE '~'" : "") + ") ORDER BY " +
            (store ? "q.Keeper," : "") + "q.Name,q.Id";
    }
    /// <summary>Допустимые поля SearchResult.xslt и локальный код. Подзапросы не меняют множество строк.</summary>
    internal static readonly IReadOnlyDictionary<string,string> StoreSortFields = new Dictionary<string,string>
    {
        ["Склад"]="Склад", ["IBAN"]="IBAN", ["КодСклада"]="КодСклада", ["Филиал"]="Филиал",
        ["Примечание"]="Примечание", ["От"]="От", ["По"]="До",
        ["ТипыСкладов.ТипСклада"]="(SELECT t.ТипСклада FROM dbo.ТипыСкладов t WHERE t.КодТипаСклада=s.КодТипаСклада)",
        ["МестоХранения"]="ISNULL(CONVERT(nvarchar(max),(SELECT m.МестоХранения FROM dbo.МестаХранения m WHERE m.КодМестаХранения=s.КодМестаХранения)),CASE WHEN s.КодМестаХранения IS NOT NULL THEN N'#'+CONVERT(nvarchar(11),s.КодМестаХранения) END)",
        ["Ресурсы.РесурсРус"]="(SELECT r.РесурсРус FROM dbo.Ресурсы r WHERE r.КодРесурса=s.КодРесурса)",
        ["Хранитель"]="ISNULL(CONVERT(nvarchar(max),(SELECT k.Кличка FROM dbo.vwЛица k WHERE k.КодЛица=s.КодХранителя)),CASE WHEN s.КодХранителя IS NOT NULL THEN N'#'+CONVERT(nvarchar(11),s.КодХранителя) END)",
        ["Распорядитель"]="ISNULL(CONVERT(nvarchar(max),(SELECT m.Кличка FROM dbo.vwЛица m WHERE m.КодЛица=s.КодРаспорядителя)),CASE WHEN s.КодРаспорядителя IS NOT NULL THEN N'#'+CONVERT(nvarchar(11),s.КодРаспорядителя) END)",
        ["ПодразделениеРаспорядителя"]="ISNULL(CONVERT(nvarchar(max),(SELECT d.Подразделение FROM dbo.vwПодразделенияЛиц d WHERE d.КодПодразделенияЛица=s.КодПодразделенияРаспорядителя)),CASE WHEN s.КодПодразделенияРаспорядителя IS NOT NULL THEN N'#'+CONVERT(nvarchar(11),s.КодПодразделенияРаспорядителя) END)"
    };

    /// <summary>DS_user. Только подписи утверждённых условий, без чтения текста запроса.</summary>
    internal const string SELECT_StoreQueryChoices = """
        SELECT КодУсловия AS Id, ТипУсловия AS Kind,
               CASE WHEN @Russian=1 THEN Условие ELSE УсловиеЛат END AS Caption
        FROM dbo.НастройкиУсловия
        WHERE ТипУсловия=@Kind AND КодУсловия IN @Ids
        ORDER BY Caption, КодУсловия
        """;

    /// <summary>DS_person. Имена столбцов заданы здесь, значения передаются через Dapper.</summary>
    internal static string StorePageSql(Stores.StoreFilter f, DynamicParameters args, bool legacy,
        Stores.StoreQueryPredicate[] additional, bool captions, bool grid = false)
    {
        if (f.Query != null && additional.Length==0) throw Stores.StoreQueryCatalog.Unavailable();
        var clauses = new List<string>();
        foreach (var predicate in additional)
            clauses.Add(StoreCondition(predicate, false));
        var count = 0;
        string Parameter(object value, string? name = null)
        {
            name ??= (grid ? "baseP" : "p") + count++;
            args.Add(name,value);
            return "@" + name;
        }

        string? Text(Stores.StoreText? input, params string[] columns)
        {
            if (input == null) return null;
            var mode = input.Mode;
            if (mode is <11 or >24 || input.Value.Length > 255) throw new FormatException("Неверное текстовое условие.");
            var value = string.Join(" ",input.Value.Split(" \u00a0\t\n\r'\u0060\"_[]{}()/\\%@&$:;!?".ToCharArray(),
                StringSplitOptions.RemoveEmptyEntries));
            value = System.Text.RegularExpressions.Regex.Replace(value, @"\s+", " ").Trim();
            if (value.Length == 0 && mode < 23)
            {
                if (input.Value.Length > 0) throw new FormatException("В условии нет слов для поиска.");
                return null;
            }
            var words = value.Replace("~","~~").Split(' ');
            string[] patterns = mode switch
            {
                13 or 14 => [Parameter("%" + string.Join("%",words) + "%")],
                21 or 22 => [Parameter(value)],
                23 or 24 => [Parameter("")],
                _ => words.Select((x,i) => Parameter((mode is 17 or 18 ? "% " : "%") + x +
                    (mode is 19 or 20 ? " %" : "%"), columns.Length == 4 && i == 0 ? "Pattern" : null)).ToArray()
            };
            string Match(string column)
            {
                var field = mode switch { 17 or 18 => $"(' ' + {column})",19 or 20 => $"({column} + ' ')",_ => column };
                var parts = patterns.Select(p => mode >= 21 ? $"{field} = {p}" : $"{field} LIKE {p} ESCAPE '~'");
                var join = mode is 15 or 16 or 18 or 20 ? " OR " : " AND ";
                return (mode % 2 == 0 ? "NOT " : "") + "(" + string.Join(join,parts) + ")";
            }
            return "(" + string.Join(" OR ",columns.Select(Match)) + ")";
        }

        void Add(string? condition)
        {
            if (condition != null) clauses.Add(condition);
        }
        if (legacy) Add("""
            (@Pattern IS NULL OR КодСклада=@Code
               OR Склад LIKE @Pattern ESCAPE '~' OR IBAN LIKE @Pattern ESCAPE '~'
               OR Филиал LIKE @Pattern ESCAPE '~' OR Примечание LIKE @Pattern ESCAPE '~')
            """);
        var general = Text(f.Text,"Склад","IBAN","Филиал","Примечание");
        if (general != null)
        {
            var raw = f.Text!.Value;
            if (raw.Length is >=1 and <=9 && raw.All(char.IsAsciiDigit))
                general = $"({general} OR КодСклада={Parameter(int.Parse(raw),"Code")})";
            Add(general);
        }
        var iban = Text(f.Iban,"IBAN");
        Add(iban);
        if (f.Name?.Mode == 10021) Add("Склад=" + Parameter(new string('_',21)));
        else Add(iban == null ? Text(f.Name,"Склад","IBAN") : Text(f.Name,"Склад"));
        Add(Text(f.Department,"Филиал"));
        Add(Text(f.Description,"Примечание"));

        void Codes(Stores.StoreList? list, string field)
        {
            if (list == null) return;
            if (list.Ids.Length > 500 || list.Ids.Any(x => x <= 0 && !(field == "КодТипаСклада" && x == -1)))
                throw new FormatException("Неверный список кодов.");
            Add(list.Mode switch
            {
                1 or 2 when list.Ids.Length > 0 => field + (list.Mode == 1 ? " IN " : " NOT IN ") + Parameter(list.Ids.ToArray()),
                3 => field + " IS NOT NULL", 4 => field + " IS NULL",
                _ => throw new FormatException("Не задан список или режим отбора.")
            });
        }
        Codes(f.Store,"КодСклада");
        Codes(f.Type,"КодТипаСклада");
        Codes(f.Storage,"КодМестаХранения");
        Codes(f.Keeper,"КодХранителя");
        Codes(f.Manager,"КодРаспорядителя");
        Codes(f.ManagerDepartment,"КодПодразделенияРаспорядителя");
        Codes(f.Resource,"КодРесурса");
        Codes(f.Agreement,"КодДоговора");

        if (f.Valid is {} valid)
        {
            if (valid.Mode is <0 or >4) throw new FormatException("Неверный режим даты.");
            if (valid.Mode == 4) Add("От IS NULL AND До IS NULL");
            else if (valid.Day is {} day)
            {
                if (day.Year < 1753) throw new FormatException("Дата вне диапазона SQL Server.");
                var date = day.ToDateTime(TimeOnly.MinValue);
                if (valid.Mode == 2) Add("От >= " + Parameter(date));
                else if (valid.Mode == 3)
                    Add(day == DateOnly.MaxValue ? "До IS NOT NULL" : "До <= " + Parameter(date.AddDays(1)));
                else
                {
                    args.Add("Day",date);
                    static string Active(string party) => $"""
                        (s.{party} IS NULL OR EXISTS (SELECT 1 FROM dbo.vwКарточкиФизЛиц c
                            WHERE c.КодЛица=s.{party} AND c.От<=@Day AND c.До>@Day)
                        OR EXISTS (SELECT 1 FROM dbo.vwКарточкиЮрЛиц c
                            WHERE c.КодЛица=s.{party} AND c.От<=@Day AND c.До>@Day))
                        """;
                    Add((valid.Mode == 1 ? "NOT " : "") + "((От IS NULL OR От<=@Day) AND (До IS NULL OR До>@Day) AND "
                        + Active("КодХранителя") + " AND " + Active("КодРаспорядителя") + ")");
                }
            }
        }
        var keys = Stores.StorePreferenceSession.Sort(f.Sort).Split(", ",StringSplitOptions.RemoveEmptyEntries);
        var sort = string.Join(", ",keys.Select(key =>
        {
            var parts = key.Split(' ');
            return StoreSortFields[parts[0]] + (parts[1] == "DESC" ? " DESC" : " ASC");
        }));
        if (sort == "") sort = "Склад";
        if (!sort.Contains("КодСклада")) sort += ", КодСклада";
        if (grid)
            return StoreGridSource.Replace("/*filters*/",string.Concat(clauses.Select(x => " AND (" + x + ")")))
                .Replace("/*references*/", StoreReferences).Replace("/*captions*/", StoreCaptions);
        return SELECT_StoreDirectoryPage.Replace("/*sort*/",sort)
            .Replace("/*references*/",captions ? StoreReferences + " КодДоговора AS AgreementId, " : "")
            .Replace("/*captions*/",captions ? StoreCaptions + " AgreementId, " : "")
            .Replace("/*filters*/",
            string.Concat(clauses.Select(x => " AND (" + x + ")")));
    }
    internal static string StoreCondition(Stores.StoreQueryPredicate predicate, bool grid) => predicate switch
    {
        Stores.StoreQueryPredicate.HasIban => grid ? "Iban IS NOT NULL AND Iban<>''" : "s.IBAN IS NOT NULL AND s.IBAN<>''",
        Stores.StoreQueryPredicate.HasStorage => grid ? "StorageId IS NOT NULL" : "s.КодМестаХранения IS NOT NULL",
        _ => throw Stores.StoreQueryCatalog.Unavailable()
    };

    /// <summary>Страница уже отфильтрованных строк. Фрагменты формирует серверный построитель ClayGrid.</summary>
    public static string StoreGridPage(string source, string? where, string order) => $"""
        WITH Stores AS (
            SELECT q.*, COUNT(*) OVER() AS Total, ROW_NUMBER() OVER(ORDER BY {order}) AS Position
            FROM ({source}) q
            {(where == null ? "" : "WHERE " + where)}
        )
        SELECT * FROM Stores WHERE Position BETWEEN @Start AND @Finish ORDER BY Position
        """;

    /// <summary>Идентификаторы строк группы из проверенного источника и построенного сервером условия.</summary>
    public static string StoreGridIds(string source,string where) =>
        $"SELECT Id FROM ({source}) q WHERE {where}";

    private const string StoreGridSource = """
        SELECT Id, Name, Iban, Branch, Note, ValidFrom, ValidThrough, /*captions*/ AgreementId
        FROM (
            SELECT КодСклада AS Id, Склад AS Name, IBAN AS Iban, Филиал AS Branch,
                   Примечание AS Note, От AS ValidFrom, DATEADD(day,-1,До) AS ValidThrough,
                   /*references*/ КодДоговора AS AgreementId
            FROM dbo.vwСклады s
            WHERE КодСклада NOT IN @Excluded
              AND (@FilterTypes=0 OR КодТипаСклада IN @Types)
              AND (@Kind IS NULL OR (@Kind<0 AND КодТипаСклада=-1 AND КодСклада<0 AND КодРесурса=@VirtualResource)
                   OR (@Kind IN (2,-2) AND КодТипаСклада>20)
                   OR (@Kind NOT IN (2,-2) AND КодТипаСклада BETWEEN 1 AND 9))
              /*filters*/
        ) q
        """;

    private const string StoreReferences = """
        КодТипаСклада AS TypeId, КодМестаХранения AS StorageId, КодРесурса AS ResourceId,
        КодХранителя AS KeeperId, КодРаспорядителя AS ManagerId, КодПодразделенияРаспорядителя AS ManagerDepartmentId,
        """;
    private const string StoreCaptions = """
        TypeId, StorageId, ResourceId, KeeperId, ManagerId, ManagerDepartmentId,
        (SELECT t.ТипСклада FROM dbo.ТипыСкладов t WHERE t.КодТипаСклада=q.TypeId) AS TypeName,
        ISNULL(CONVERT(nvarchar(max),(SELECT m.МестоХранения FROM dbo.МестаХранения m WHERE m.КодМестаХранения=q.StorageId)),N'#'+CONVERT(nvarchar(11),q.StorageId)) AS Storage,
        (SELECT r.РесурсРус FROM dbo.Ресурсы r WHERE r.КодРесурса=q.ResourceId) AS Resource,
        ISNULL(CONVERT(nvarchar(max),(SELECT k.Кличка FROM dbo.vwЛица k WHERE k.КодЛица=q.KeeperId)),N'#'+CONVERT(nvarchar(11),q.KeeperId)) AS Keeper,
        ISNULL(CONVERT(nvarchar(max),(SELECT m.Кличка FROM dbo.vwЛица m WHERE m.КодЛица=q.ManagerId)),N'#'+CONVERT(nvarchar(11),q.ManagerId)) AS Manager,
        ISNULL(CONVERT(nvarchar(max),(SELECT d.Подразделение FROM dbo.vwПодразделенияЛиц d WHERE d.КодПодразделенияЛица=q.ManagerDepartmentId)),N'#'+CONVERT(nvarchar(11),q.ManagerDepartmentId)) AS ManagerDepartment,
        """;

    /// <summary>DS_person. Поиск по коду или общей строке в видимых складах с серверной пагинацией SQL Server 2008.</summary>
    internal const string SELECT_StoreDirectoryPage = """
        -- Один запрос для согласованного количества и строк страницы.
        WITH Stores AS (
            SELECT КодСклада AS Id, Склад AS Name, IBAN AS Iban, Филиал AS Branch,
                   Примечание AS Note, От AS ValidFrom, DATEADD(day,-1,До) AS ValidThrough,
                   /*references*/ COUNT(*) OVER() AS Total, ROW_NUMBER() OVER(ORDER BY /*sort*/) AS Position
            FROM dbo.vwСклады s
            WHERE КодСклада NOT IN @Excluded
              AND (@FilterTypes=0 OR КодТипаСклада IN @Types)
              AND (@Kind IS NULL OR (@Kind<0 AND КодТипаСклада=-1 AND КодСклада<0 AND КодРесурса=@VirtualResource)
                   OR (@Kind IN (2,-2) AND КодТипаСклада>20)
                   OR (@Kind NOT IN (2,-2) AND КодТипаСклада BETWEEN 1 AND 9))
              /*filters*/
        )
        SELECT Id, Name, Iban, Branch, Note, ValidFrom, ValidThrough, /*captions*/ Total
        FROM Stores q WHERE Position BETWEEN @Start AND @Finish ORDER BY Position
        """;

    /// <summary>DS_person. Все видимые каталоги темы либо все темы каталога, включая ещё не связанные.</summary>
    internal const string SELECT_ThemeComposition = """
        SELECT c.КодКаталога AS CatalogId, c.Каталог AS Catalog,
               t.КодТемыЛица AS ThemeId, t.ТемаЛица AS Theme, p.КодТипаЛица AS TypeId,
               CONVERT(bit, CASE WHEN EXISTS (
                   SELECT 1 FROM dbo.vwТемыЛиц_Администрирование a
                   WHERE a.КодКаталога=c.КодКаталога AND a.КодТемыЛица=t.КодТемыЛица
               ) THEN 1 ELSE 0 END) AS Administered
        FROM dbo.vwКаталоги c CROSS JOIN dbo.vwТемыЛиц t
        LEFT JOIN dbo.ТипыЛиц p ON p.КодКаталога=c.КодКаталога AND p.КодТемыЛица=t.КодТемыЛица
        WHERE (@Catalog IS NULL OR c.КодКаталога=@Catalog)
          AND (@Theme IS NULL OR t.КодТемыЛица=@Theme)
        ORDER BY c.Каталог, c.КодКаталога, t.КодТемыЛица
        """;

    /// <summary>DS_person. Изменяет ровно одну пару после повторной проверки полномочий и исходного ключа.</summary>
    internal const string SAVE_ThemeComposition = """
        SET NOCOUNT ON;
        SET XACT_ABORT ON;
        DECLARE @Actual int, @Count int, @Result int;
        BEGIN TRY
            BEGIN TRANSACTION;
            -- Блокировка диапазона по уникальной паре действует и при отсутствии строки.
            SELECT @Actual=MAX(КодТипаЛица), @Count=COUNT(*)
            FROM dbo.ТипыЛиц WITH (UPDLOCK,HOLDLOCK)
            WHERE КодКаталога=@Catalog AND КодТемыЛица=@Theme;

            IF @Actor IS NULL OR @Actor<=0 OR NOT EXISTS (
                SELECT 1 FROM dbo.vwТемыЛиц_Администрирование a WITH (HOLDLOCK)
                JOIN dbo.vwКаталоги c ON c.КодКаталога=a.КодКаталога
                JOIN dbo.vwТемыЛиц t ON t.КодТемыЛица=a.КодТемыЛица
                WHERE a.КодКаталога=@Catalog AND a.КодТемыЛица=@Theme
                  AND c.Каталог=@CatalogName AND t.ТемаЛица=@ThemeName)
                SET @Result=-1;
            ELSE IF @Include=1 AND @Expected IS NULL AND @Count=0
            BEGIN
                INSERT dbo.ТипыЛиц (КодКаталога,КодТемыЛица) VALUES (@Catalog,@Theme);
                SET @Result=@@ROWCOUNT;
            END
            ELSE IF @Include=0 AND @Count=1 AND @Actual=@Expected
            BEGIN
                IF EXISTS (SELECT 1 FROM dbo.Лица_ТипыЛиц WITH (HOLDLOCK) WHERE КодТипаЛица=@Expected)
                    SET @Result=-2;
                ELSE
                BEGIN
                    DELETE dbo.ТипыЛиц WHERE КодКаталога=@Catalog AND КодТемыЛица=@Theme AND КодТипаЛица=@Expected;
                    SET @Result=@@ROWCOUNT;
                END
            END
            ELSE SET @Result=0;

            IF @Result=1 AND (SELECT COUNT(*) FROM dbo.ТипыЛиц
                WHERE КодКаталога=@Catalog AND КодТемыЛица=@Theme)=CONVERT(int,@Include)
                COMMIT TRANSACTION;
            ELSE
            BEGIN
                ROLLBACK TRANSACTION;
                IF @Result=1 SET @Result=0;
            END
            SELECT @Result;
        END TRY
        BEGIN CATCH
            DECLARE @Number int, @Message nvarchar(4000);
            SELECT @Number=ERROR_NUMBER(), @Message=ERROR_MESSAGE();
            IF XACT_STATE()<>0 ROLLBACK TRANSACTION;
            IF @Include=0 AND @Number=547 AND CHARINDEX('"FK_Лица_ТипыЛиц_ТипыЛиц"',@Message)>0
                SELECT -2;
            ELSE RAISERROR(N'Ошибка SQL %d: %s',16,1,@Number,@Message);
        END CATCH
        """;

    /// <summary>Снимок прямых прав получателя для проверки версии. Не передавать браузеру.</summary>
    internal const string SELECT_ThemeGrantSnapshot = """
        SELECT КодПраваТипыЛиц Id, ISNULL(КодКаталога,0) Catalog, ISNULL(КодТемыЛица,0) Theme,
               CONVERT(int,МожетДаватьПрава) Flag, Изменил Editor, Изменено Stamp
        FROM dbo.ПраваТипыЛиц WHERE КодСотрудника=@Target
        ORDER BY КодПраваТипыЛиц
        """;

    // 0 в технической проекции означает SQL NULL. Выдача по одной паре не разрешает расширение области.
    private const string ManageableThemeScopes = """
        SELECT DISTINCT p.КодКаталога Catalog,p.КодТемыЛица Theme
        FROM dbo.ТипыЛиц p
        JOIN dbo.vwКаталоги c ON c.КодКаталога=p.КодКаталога
        JOIN dbo.vwТемыЛиц t ON t.КодТемыЛица=p.КодТемыЛица
        WHERE EXISTS (SELECT 1 FROM dbo.vwТемыЛиц_Администрирование a
                      WHERE a.КодКаталога=p.КодКаталога AND a.КодТемыЛица=p.КодТемыЛица)
           OR EXISTS (SELECT 1 FROM dbo.ПраваТипыЛиц d WHERE d.КодСотрудника=@Actor
                      AND d.КодКаталога=p.КодКаталога AND d.КодТемыЛица IS NULL AND d.МожетДаватьПрава=1)
        UNION
        SELECT d.КодКаталога,0 FROM dbo.ПраваТипыЛиц d JOIN dbo.vwКаталоги c ON c.КодКаталога=d.КодКаталога
        WHERE d.КодСотрудника=@Actor AND d.КодТемыЛица IS NULL AND d.МожетДаватьПрава=1
        UNION
        SELECT 0,d.КодТемыЛица FROM dbo.ПраваТипыЛиц d JOIN dbo.vwТемыЛиц t ON t.КодТемыЛица=d.КодТемыЛица
        WHERE d.КодСотрудника=@Actor AND d.КодКаталога IS NULL AND d.МожетДаватьПрава=1
        """;

    /// <summary>Области, в которых исполнитель может управлять назначениями.</summary>
    internal const string SELECT_ManageableThemeScopes = ManageableThemeScopes;

    /// <summary>Передача права требует собственного делегирования на всю выбранную область.</summary>
    internal const string SELECT_CanDelegateTheme = """
        SELECT CAST(CASE WHEN EXISTS (
            SELECT 1 FROM dbo.ПраваТипыЛиц r
            WHERE r.КодСотрудника=@Actor AND r.МожетДаватьПрава=1
              AND (r.КодКаталога IS NULL OR r.КодКаталога=@Catalog)
              AND (r.КодТемыЛица IS NULL OR r.КодТемыЛица=@Theme)
        ) THEN 1 ELSE 0 END AS bit)
        """;

    /// <summary>DS_person. Атомарное изменение только подтверждённых прямых прав одного получателя.</summary>
    internal static readonly string SAVE_ThemeGrants = $$"""
        SET XACT_ABORT ON;
        DECLARE @xml xml=CONVERT(xml,@Payload);
        DECLARE @before TABLE(Id int PRIMARY KEY,Catalog int,Theme int,Flag int,Editor int,Stamp datetime);
        DECLARE @live TABLE(Id int PRIMARY KEY,Catalog int,Theme int,Flag int,Editor int,Stamp datetime);
        DECLARE @diff TABLE(Catalog int,Theme int,Flag int,PRIMARY KEY(Catalog,Theme));
        INSERT @before SELECT n.value('@id','int'),n.value('@c','int'),n.value('@t','int'),
            n.value('@f','int'),n.value('@e','int'),CONVERT(datetime,n.value('@s','varchar(23)'),126)
            FROM @xml.nodes('/grants/old') x(n);
        INSERT @diff SELECT n.value('@c','int'),n.value('@t','int'),n.value('@f','int')
            FROM @xml.nodes('/grants/change') x(n);
        BEGIN TRY
          BEGIN TRANSACTION;
          -- Сериализуем пересекающиеся изменения обеих осей по получателю, включая пустой диапазон.
          INSERT @live SELECT КодПраваТипыЛиц,ISNULL(КодКаталога,0),ISNULL(КодТемыЛица,0),
            МожетДаватьПрава,Изменил,Изменено FROM dbo.ПраваТипыЛиц WITH(UPDLOCK,HOLDLOCK)
            WHERE КодСотрудника=@Target;
          IF @Target=@Actor OR @Target<=0 OR @Actor<=0
            OR EXISTS(SELECT * FROM @live EXCEPT SELECT * FROM @before)
            OR EXISTS(SELECT * FROM @before EXCEPT SELECT * FROM @live)
          BEGIN ROLLBACK; SELECT 0; RETURN; END;
          DECLARE @scope TABLE(Catalog int,Theme int,PRIMARY KEY(Catalog,Theme));
          DECLARE @locks int;
          SELECT @locks=COUNT(*) FROM dbo.ПраваТипыЛиц WITH(UPDLOCK,HOLDLOCK) WHERE КодСотрудника=@Actor;
          SELECT @locks=COUNT(*) FROM dbo.ТипыЛиц WITH(HOLDLOCK);
          INSERT @scope {{ManageableThemeScopes}};
          IF EXISTS (SELECT Catalog,Theme FROM @diff EXCEPT SELECT Catalog,Theme FROM @scope)
             OR EXISTS (SELECT 1 FROM @diff WHERE Flag NOT IN(-1,0,1) OR Catalog+CONVERT(bigint,Theme)=0)
             OR EXISTS (SELECT 1 FROM @diff d WHERE d.Flag=1 AND NOT EXISTS (
                     SELECT 1 FROM dbo.ПраваТипыЛиц r WITH (HOLDLOCK)
                     WHERE r.КодСотрудника=@Actor AND r.МожетДаватьПрава=1
                       AND (r.КодКаталога IS NULL OR r.КодКаталога=d.Catalog)
                       AND (r.КодТемыЛица IS NULL OR r.КодТемыЛица=d.Theme)))
             OR EXISTS (SELECT 1 FROM @live l JOIN @diff d ON l.Catalog=d.Catalog AND l.Theme=d.Theme
                 WHERE l.Flag=1 AND d.Flag<>1 AND NOT EXISTS (
                     SELECT 1 FROM dbo.ПраваТипыЛиц r WITH(UPDLOCK,HOLDLOCK)
                     WHERE r.КодСотрудника<>@Target AND r.МожетДаватьПрава=1
                       AND ISNULL(r.КодКаталога,0)=l.Catalog AND ISNULL(r.КодТемыЛица,0)=l.Theme))
          BEGIN ROLLBACK; SELECT 0; RETURN; END;
          DELETE r FROM dbo.ПраваТипыЛиц r JOIN @live l ON l.Id=r.КодПраваТипыЛиц
            JOIN @diff d ON l.Catalog=d.Catalog AND l.Theme=d.Theme
            WHERE r.КодСотрудника=@Target AND d.Flag=-1;
          UPDATE r SET МожетДаватьПрава=d.Flag,Изменил=@Actor,Изменено=GETUTCDATE()
            FROM dbo.ПраваТипыЛиц r JOIN @live l ON l.Id=r.КодПраваТипыЛиц
            JOIN @diff d ON l.Catalog=d.Catalog AND l.Theme=d.Theme
            WHERE r.КодСотрудника=@Target AND d.Flag>=0 AND l.Flag<>d.Flag;
          INSERT dbo.ПраваТипыЛиц(КодСотрудника,КодКаталога,КодТемыЛица,МожетДаватьПрава,Изменил,Изменено)
            SELECT @Target,NULLIF(d.Catalog,0),NULLIF(d.Theme,0),d.Flag,@Actor,GETUTCDATE()
            FROM @diff d WHERE d.Flag>=0 AND NOT EXISTS (
                SELECT 1 FROM @live l WHERE l.Catalog=d.Catalog AND l.Theme=d.Theme);
          DECLARE @after TABLE(Id int PRIMARY KEY,Catalog int,Theme int,Flag int,Editor int,Stamp datetime);
          INSERT @after SELECT КодПраваТипыЛиц,ISNULL(КодКаталога,0),ISNULL(КодТемыЛица,0),
            МожетДаватьПрава,Изменил,Изменено FROM dbo.ПраваТипыЛиц WHERE КодСотрудника=@Target;
          IF EXISTS (SELECT l.* FROM @live l WHERE NOT EXISTS (
             SELECT 1 FROM @diff d WHERE d.Catalog=l.Catalog AND d.Theme=l.Theme) EXCEPT SELECT * FROM @after)
             OR EXISTS (SELECT Catalog,Theme,Flag FROM @diff WHERE Flag>=0 EXCEPT SELECT Catalog,Theme,Flag FROM @after)
             OR EXISTS (SELECT 1 FROM @after a JOIN @diff d ON a.Catalog=d.Catalog AND a.Theme=d.Theme WHERE d.Flag=-1)
             OR (SELECT COUNT(*) FROM @after)<>(SELECT COUNT(*) FROM @live l WHERE NOT EXISTS (
                SELECT 1 FROM @diff d WHERE d.Catalog=l.Catalog AND d.Theme=l.Theme))+(SELECT COUNT(*) FROM @diff WHERE Flag>=0)
          BEGIN ROLLBACK; SELECT 0; RETURN; END;
          COMMIT; SELECT 1;
        END TRY
        BEGIN CATCH
          IF @@TRANCOUNT>0 ROLLBACK;
          DECLARE @message nvarchar(2048)=ERROR_MESSAGE();
          RAISERROR(N'%s',16,1,@message);
        END CATCH;
        """;

    /// <summary>DS_user. Код сотрудника для совпадающего телефона. Набор колонок зависит от версии процедуры.</summary>
    internal const string SELECT_ThemeSubscribers = "EXEC dbo.sp_Абоненты_Поиск @Search=@Number";

    /// <summary>DS_user. История либо работающие получатели, ФИО в порядках DsoEmployee.</summary>
    internal const string SELECT_ThemeEmployees = """
        DECLARE @phones xml = CONVERT(xml,@EmployeeIds);
        DECLARE @a varchar(50)=dbo.fn_ReplaceRusLat(@Word1),
                @b varchar(50)=dbo.fn_ReplaceRusLat(@Word2),
                @c varchar(50)=dbo.fn_ReplaceRusLat(@Word3);
        -- Однофамильцев различаем и при разрешении одного ID, до ограничения выдачи.
        SELECT TOP (@Take) e.КодСотрудника,
          e.Сотрудник + CASE WHEN e.Дополнение<>'' THEN ' ('+e.Дополнение+')' ELSE '' END
            + CASE WHEN EXISTS (SELECT 1 FROM dbo.Сотрудники other
                         WHERE other.Сотрудник=e.Сотрудник AND other.КодСотрудника<>e.КодСотрудника
                           AND (@History=1 OR (other.Состояние=0 AND other.AccountDisabled=0
                               AND NULLIF(LTRIM(RTRIM(other.Login)),'') IS NOT NULL AND DATALENGTH(other.SID)>0
                               AND (other.AccountExpires IS NULL OR other.AccountExpires>GETUTCDATE()))))
                   THEN ' (№ '+CONVERT(varchar(11),e.КодСотрудника)+')' ELSE '' END AS Сотрудник,
          e.Employee,e.Состояние
        FROM dbo.Сотрудники e
        WHERE (@History=1 OR (e.Состояние=0 AND e.AccountDisabled=0
               AND NULLIF(LTRIM(RTRIM(e.Login)),'') IS NOT NULL AND DATALENGTH(e.SID)>0
               AND (e.AccountExpires IS NULL OR e.AccountExpires>GETUTCDATE())))
          AND (@Id IS NULL OR e.КодСотрудника=@Id)
          AND (@Count=0 OR e.КодСотрудника=@Code OR
            EXISTS (SELECT 1 FROM @phones.nodes('/id') phones(n) WHERE n.value('(text())[1]','int')=e.КодСотрудника)
            OR (@Count=1 AND (CHARINDEX(' '+@a,' '+e.ФамилияRL)>0 OR CHARINDEX(@a,e.LastName)=1
                OR CHARINDEX(@a,e.ИмяRL)=1 OR CHARINDEX(@a,e.FirstName)=1))
            OR (@Count=2 AND (
                (CHARINDEX(' '+@a,' '+e.ФамилияRL)>0 AND CHARINDEX(' '+@b,' '+e.ФамилияRL)>0)
                OR ((CHARINDEX(@a,e.ФамилияRL)=1 OR CHARINDEX(@a,e.LastName)=1)
                    AND (CHARINDEX(@b,e.ИмяRL)=1 OR CHARINDEX(@b,e.FirstName)=1))
                OR ((CHARINDEX(@a,e.ИмяRL)=1 OR CHARINDEX(@a,e.FirstName)=1)
                    AND (CHARINDEX(@b,e.ФамилияRL)=1 OR CHARINDEX(@b,e.LastName)=1
                         OR CHARINDEX(@b,e.ОтчествоRL)=1 OR CHARINDEX(@b,e.MiddleName)=1))))
            OR (@Count=3 AND (
                ((CHARINDEX(@a,e.ФамилияRL)=1 OR CHARINDEX(@a,e.LastName)=1)
                  AND (CHARINDEX(@b,e.ИмяRL)=1 OR CHARINDEX(@b,e.FirstName)=1)
                  AND (CHARINDEX(@c,e.ОтчествоRL)=1 OR CHARINDEX(@c,e.MiddleName)=1))
                OR ((CHARINDEX(@a,e.ИмяRL)=1 OR CHARINDEX(@a,e.FirstName)=1)
                  AND (CHARINDEX(@b,e.ОтчествоRL)=1 OR CHARINDEX(@b,e.MiddleName)=1)
                  AND (CHARINDEX(@c,e.ФамилияRL)=1 OR CHARINDEX(@c,e.LastName)=1)))))
        ORDER BY CASE WHEN e.КодСотрудника=@Code THEN 0 ELSE 1 END,e.Сотрудник,e.КодСотрудника
        """;

    /// <summary>DS_person. Видимые назначения и признаки пересечения с выбранной темой и каталогом.</summary>
    internal const string SELECT_ThemeAssignments = """
        SELECT p.КодПраваТипыЛиц Id,p.КодСотрудника EmployeeId,p.КодКаталога CatalogId,p.КодТемыЛица ThemeId,
          CASE WHEN @Russian=1 THEN s.Сотрудник + CASE WHEN s.Дополнение<>'' THEN ' ('+s.Дополнение+')' ELSE '' END
               ELSE s.Employee + CASE WHEN s.Addition<>'' THEN ' ('+s.Addition+')' ELSE '' END END EmployeeName,
          CAST(p.МожетДаватьПрава AS bit) Responsible,c.Каталог CatalogName,t.ТемаЛица ThemeName,
          CASE WHEN p.Изменил=0 THEN N'Автор не указан'
               WHEN @Russian=1 THEN a.Сотрудник + CASE WHEN a.Дополнение<>'' THEN ' ('+a.Дополнение+')' ELSE '' END
               ELSE a.Employee + CASE WHEN a.Addition<>'' THEN ' ('+a.Addition+')' ELSE '' END END Author,
          p.Изменено Edited,
          CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.ТипыЛиц k WHERE k.КодКаталога=@Catalog AND k.КодТемыЛица=p.КодТемыЛица)
            THEN 1 ELSE 0 END AS bit) InSelectedCatalog,
          CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.ТипыЛиц k WHERE k.КодКаталога=p.КодКаталога AND k.КодТемыЛица=@Theme)
            THEN 1 ELSE 0 END AS bit) HasSelectedTheme,
          CAST(CASE WHEN t.L<=ch.L AND t.R>=ch.R THEN 1 ELSE 0 END AS bit) Ancestor
        FROM dbo.ПраваТипыЛиц p
        JOIN Инвентаризация.dbo.Сотрудники s ON s.КодСотрудника=p.КодСотрудника
        LEFT JOIN Инвентаризация.dbo.Сотрудники a ON a.КодСотрудника=p.Изменил
        LEFT JOIN dbo.vwКаталоги c ON c.КодКаталога=p.КодКаталога
        LEFT JOIN dbo.vwТемыЛиц t ON t.КодТемыЛица=p.КодТемыЛица
        LEFT JOIN dbo.vwТемыЛиц ch ON ch.КодТемыЛица=@Theme
        WHERE (@Employee IS NULL OR p.КодСотрудника=@Employee)
          AND (@Catalog IS NULL OR p.КодКаталога=@Catalog OR p.КодКаталога IS NULL)
          AND (@Catalog IS NULL OR @Catalog=0 OR EXISTS (SELECT 1 FROM dbo.vwКаталоги WHERE КодКаталога=@Catalog))
          AND (@Theme IS NULL OR @Theme=0 OR ch.КодТемыЛица IS NOT NULL)
          AND (p.КодСотрудника=@Actor OR (a.КодСотрудника IS NOT NULL
            AND (p.КодКаталога IS NULL OR c.КодКаталога IS NOT NULL)
            AND (p.КодТемыЛица IS NULL OR t.КодТемыЛица IS NOT NULL)
            AND (EXISTS (SELECT 1 FROM dbo.vwТемыЛиц_Администрирование v
                  WHERE v.КодТемыЛица=p.КодТемыЛица AND v.КодКаталога=p.КодКаталога)
                OR EXISTS (SELECT 1 FROM dbo.ПраваТипыЛиц own WHERE own.КодСотрудника=@Actor
                    AND own.КодКаталога=p.КодКаталога AND own.КодТемыЛица IS NULL AND own.МожетДаватьПрава=1))))
        """;

    /// <summary>Прямые отметки своего каталога на DS_person, без унаследованных прав.</summary>
    internal const string SELECT_OwnThemeMarks = """
        SELECT DISTINCT ISNULL(p.КодТемыЛица,0) FROM dbo.ПраваТипыЛиц p
        JOIN dbo.vwКаталоги c ON c.КодКаталога=p.КодКаталога
        WHERE p.КодСотрудника=@Actor AND p.КодКаталога=@Catalog
        """;

    /// <summary>Фактические пары для просмотра состава каталога на DS_person.</summary>
    internal const string SELECT_ThemeMembership = """
        SELECT DISTINCT p.КодТемыЛица FROM dbo.ТипыЛиц p
        JOIN dbo.vwКаталоги c ON c.КодКаталога=p.КодКаталога
        JOIN dbo.vwТемыЛиц t ON t.КодТемыЛица=p.КодТемыЛица
        WHERE p.КодКаталога=@Catalog
        """;

    /// <summary>Личное раскрытие дерева тем на DS_user. Строка клиента приоритетнее общей.</summary>
    internal const string SELECT_ThemeExpansion = """
        SELECT TOP (1) Значение FROM dbo.vwНастройки
        WHERE Параметр='ThemeTreeTemplate' AND КодНастройкиОбщей=0
          AND КодНастройкиКлиента IN (0,@Client)
        ORDER BY КодНастройкиКлиента DESC
        """;

    /// <summary>Запись только раскрытия, для текущего сотрудника через DS_user.</summary>
    internal const string INSERT_ThemeExpansion = """
        INSERT dbo.vwНастройки (КодНастройкиКлиента,КодНастройкиОбщей,Параметр,Значение)
        VALUES (@Client,0,'ThemeTreeTemplate',@Value)
        """;

    // Поиск по префиксам всех слов. CHARINDEX сохраняет буквальный смысл %, _ и скобок.
    private const string PersonLookupFilter = """
        SELECT TOP (@Take) Id, Name
        FROM Choices
        WHERE (@Id IS NULL OR Id = @Id)
          AND (Id = @Code OR NOT EXISTS (
              SELECT 1 FROM @terms.nodes('/w') words(n)
              WHERE CHARINDEX(N' ' + n.value('(text())[1]', 'nvarchar(256)'), N' ' + Name) = 0))
        ORDER BY CASE WHEN Id = @Code THEN 0 WHEN Id = 0 THEN 1 ELSE 2 END, Name, Id
        """;

    /// <summary>DS_person. Поиск каталогов и разрешение ID только в видимом наборе.</summary>
    internal const string SELECT_PersonCatalogChoices = """
        DECLARE @terms xml = CONVERT(xml,@Words);
        WITH Choices AS (
            SELECT КодКаталога AS Id, Каталог AS Name FROM dbo.vwКаталоги
            UNION ALL SELECT 0, N'Все каталоги' WHERE @IncludeAll=1
        )
        """ + " " + PersonLookupFilter;

    /// <summary>DS_person. Контекст каталога одинаков для подсказок и загрузки темы по ID.</summary>
    internal const string SELECT_PersonThemeChoices = """
        DECLARE @terms xml = CONVERT(xml,@Words);
        WITH Choices AS (
            SELECT t.КодТемыЛица AS Id, t.ТемаЛица AS Name FROM dbo.vwТемыЛиц t
            WHERE @Catalog IS NULL OR EXISTS (
                SELECT 1 FROM dbo.ТипыЛиц p JOIN dbo.vwКаталоги c ON c.КодКаталога=p.КодКаталога
                WHERE p.КодКаталога=@Catalog AND p.КодТемыЛица=t.КодТемыЛица)
            UNION ALL SELECT 0, N'Все темы' WHERE @IncludeAll=1 AND
                (@Catalog IS NULL OR EXISTS (SELECT 1 FROM dbo.vwКаталоги WHERE КодКаталога=@Catalog))
        )
        """ + " " + PersonLookupFilter;

    // Пара определяется КодТипаЛица, а не подписью или одним КодТемыЛица.
    private const string VisiblePersonTypes = """
        FROM dbo.vwТипыЛицСотрудника p
        JOIN dbo.vwТемыЛиц t ON t.КодТемыЛица=p.КодТемыЛица
        JOIN dbo.vwКаталоги c ON c.КодКаталога=p.КодКаталога
        WHERE (@Catalog IS NULL OR p.КодКаталога=@Catalog)
        """;

    /// <summary>Ключи строк одноимённой колонки списков F02/F03 по условию ClayGrid.</summary>
    internal static string PersonListKeys(bool types, string predicate)
    {
        var source = types
            ? "SELECT p.КодТипаЛица AS Id, t.ТемаЛица AS Name " + VisiblePersonTypes
            : "SELECT КодКаталога AS Id, Каталог AS Name FROM dbo.vwКаталоги";
        return $"SELECT Id FROM ({source}) AS visible WHERE {predicate}";
    }

    /// <summary>DS_person. Подпись типа для DsoTypes и проверка ID в текущем каталоге.</summary>
    internal const string SELECT_PersonTypeChoices = """
        SELECT TOP (@Take) p.КодТипаЛица AS Id, c.Каталог + '/' + t.ТемаЛица AS Name
        """ + " " + VisiblePersonTypes + """
         AND (@Id IS NULL OR p.КодТипаЛица=@Id)
         AND (@Text=N'' OR p.КодТипаЛица=@Code OR (@Code IS NULL AND
              Инвентаризация.dbo.fn_ReplaceRusLat(c.Каталог + '/' + t.ТемаЛица)
                LIKE Инвентаризация.dbo.fn_ReplaceRusLat(Инвентаризация.dbo.fn_ReplaceKeySymbols(@Text)) + '%'))
        ORDER BY c.Каталог,t.ТемаЛица,p.КодТипаЛица
        """;

    /// <summary>DS_person. Список каталога или разрешённые пары досье по явно переданным темам.</summary>
    internal const string SELECT_AvailablePersonTypes = """
        DECLARE @themes xml = CONVERT(xml,@ThemeIds);
        SELECT p.КодТипаЛица AS Id, p.КодКаталога AS CatalogId, p.КодТемыЛица AS ThemeId,
               c.Каталог AS CatalogName, t.ТемаЛица AS ThemeName
        """ + " " + VisiblePersonTypes + """
         AND (@ThemeIds IS NULL OR EXISTS (SELECT 1 FROM @themes.nodes('/id') ids(n)
                                          WHERE n.value('(text())[1]','int')=p.КодТемыЛица))
        ORDER BY t.ТемаЛица,c.Каталог,p.КодТипаЛица
        """;

    /// <summary>DS_person. Метаданные видимых текущих типов по ID без расширения набора.</summary>
    internal const string SELECT_PersonTypesByIds = """
        DECLARE @types xml = CONVERT(xml,@TypeIds);
        SELECT p.КодТипаЛица AS Id, p.КодКаталога AS CatalogId, p.КодТемыЛица AS ThemeId,
               c.Каталог AS CatalogName, t.ТемаЛица AS ThemeName
        """ + " " + VisiblePersonTypes + """
         AND EXISTS (SELECT 1 FROM @types.nodes('/id') ids(n)
                     WHERE n.value('(text())[1]','int')=p.КодТипаЛица)
        ORDER BY t.ТемаЛица,c.Каталог,p.КодТипаЛица
        """;

    /// <summary>DS_person. Видимый каталог для точного ограничения дерева типов лиц.</summary>
    internal const string SELECT_PersonThemeCatalog = """
        SELECT Каталог FROM dbo.vwКаталоги WHERE КодКаталога = @CatalogId
        """;

    /// <summary>DS_person. Видимые темы из search.aspx, без выдачи скрытых родителей.</summary>
    public const string SELECT_PersonThemeTree = """
        -- Сначала административные строки, затем отсутствующие среди них узлы дерева.
        WITH Visible AS (
            SELECT DISTINCT КодТемыЛица, ТемаЛица, Parent, L, R, 1 AS CanReturn
            FROM dbo.vwТемыЛиц_Администрирование WHERE КодТемыЛица IS NOT NULL
            UNION
            SELECT t.КодТемыЛица, t.ТемаЛица, t.Parent, t.L, t.R, t.[type]
            FROM dbo.vwТемыЛиц_Tree t
            WHERE NOT EXISTS (SELECT 1 FROM dbo.vwТемыЛиц_Администрирование a
                              WHERE a.КодТемыЛица = t.КодТемыЛица)
        )
        SELECT v.КодТемыЛица AS Id, v.ТемаЛица AS Name, v.Parent, v.L, v.R, v.CanReturn
        FROM Visible v
        WHERE @CatalogId IS NULL OR EXISTS (
            SELECT 1 FROM dbo.ТипыЛиц p
            JOIN dbo.vwКаталоги c ON c.КодКаталога = p.КодКаталога
            JOIN dbo.vwТемыЛиц t ON t.КодТемыЛица = p.КодТемыЛица
            WHERE p.КодКаталога = @CatalogId AND p.КодТемыЛица = v.КодТемыЛица)
        ORDER BY v.L, v.КодТемыЛица
        """;

    // Область меню V3 на DS_person. Сотрудник уже определён на DS_user.
    internal const string SELECT_ResourceMenuAccess = """
        SELECT TOP (1) 1 FROM dbo.ПраваРесурсы p
        JOIN dbo.Ресурсы a ON p.КодРесурса=a.КодРесурса
        JOIN dbo.Ресурсы r ON a.L<=r.L AND a.R>=r.R
        WHERE r.КодРесурса=@Id AND p.КодСотрудника=@Actor
        """;

    // Если ресурс исчез, результат отсутствует. Отсутствие права записи возвращает 0.
    internal const string SELECT_ResourceEditAccess = """
        SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.vwРесурсыТекущегоСотрудника_Редактирование e
                     WHERE e.КодРесурса=r.КодРесурса) THEN 1 ELSE 0 END
        FROM dbo.Ресурсы r WHERE r.КодРесурса=@Id
        """;

    internal const string SP_ResourceRights = "dbo.sp_СотрудникиРесурсы";

    /// <summary>Видимые лица по набору кодов на DS_person, без запроса на каждую строку.</summary>
    public const string SELECT_PersonLookupSet = """
        DECLARE @list xml=CONVERT(xml,@Ids);
        SELECT p.КодЛица, p.Кличка FROM dbo.vwЛица p
        JOIN @list.nodes('/p') x(n) ON p.КодЛица=x.n.value('@id','int')
        """;

    /// <summary>DS_person. Простой поиск либо восстановление по ID с одинаковыми ограничениями.</summary>
    internal static string BuildPersonSimpleSelect(Persons.PersonSimpleLookupFilter? filter,
        int wordCount, bool startsWith, int? id, out DynamicParameters parameters)
    {
        parameters = new DynamicParameters();
        var conditions = new List<string>();
        for (var index = 0; index < wordCount; index++)
        {
            // fn_ReplaceKeySymbols сохраняет буквальный смысл спецсимволов LIKE.
            // Префикс «% » соответствует началу любого слова, «%» — вхождению в любом месте.
            conditions.Add($"(' ' + НазваниеRL LIKE '{(startsWith ? "% " : "%")}' + " +
                $"Инвентаризация.dbo.fn_ReplaceRusLat(Инвентаризация.dbo.fn_ReplaceKeySymbols(@SearchWord{index})) + '%')");
        }
        if (filter is not null)
        {
            AddPersonSimpleIds(conditions, parameters, "КодЛица", filter.Ids, filter.NotIds);
            AddPersonSimpleIds(conditions, parameters, "ТипЛица", filter.PersonTypes, null);
            AddPersonSimpleFlag(conditions, "ГосОрганизация", filter.IsState);
            AddPersonSimpleFlag(conditions, "Проверено", filter.IsChecked);
            if (filter.IsBank is not null)
                conditions.Add(filter.IsBank.Value ? "(БИК <> '' OR SWIFT <> '')" : "(БИК = '' AND SWIFT = '')");
            AddPersonSimpleStrings(conditions, parameters, "ИНН", filter.Inns, filter.NotInns);
            AddPersonSimpleIds(conditions, parameters, "КодТерритории", filter.TerritoryIds, filter.NotTerritoryIds);
            AddPersonSimpleIds(conditions, parameters, "КодБизнесПроекта", filter.BusinessProjectIds, filter.NotBusinessProjectIds);
        }
        if (id is not null) conditions.Add("КодЛица = @Id");
        var where = conditions.Count == 0 ? "" : $"WHERE {string.Join(" AND ", conditions)}";
        return id is null
            ? $"""
                SELECT TOP (@LimitPlusOne) КодЛица, -- идентификатор лица
                       Кличка -- отображаемый псевдоним
                FROM dbo.vwЛица
                {where}
                ORDER BY Кличка, КодЛица
                """
            : $"""
                SELECT TOP (1) КодЛица, -- идентификатор лица
                       Кличка -- отображаемый псевдоним
                FROM dbo.vwЛица
                {where}
                """;
    }

    private static void AddPersonSimpleIds(List<string> conditions, DynamicParameters parameters,
        string column, IReadOnlyList<int>? included, IReadOnlyList<int>? excluded)
    {
        if (included is not null)
        {
            conditions.Add($"{column} IN @{column}Ids");
            parameters.Add($"{column}Ids", included);
        }
        if (excluded is not null)
        {
            conditions.Add($"{column} NOT IN @{column}NotIds");
            parameters.Add($"{column}NotIds", excluded);
        }
    }

    private static void AddPersonSimpleStrings(List<string> conditions, DynamicParameters parameters,
        string column, IReadOnlyList<string>? included, IReadOnlyList<string>? excluded)
    {
        if (included is not null)
        {
            conditions.Add($"{column} IN @{column}Values");
            parameters.Add($"{column}Values", included);
        }
        if (excluded is not null)
        {
            conditions.Add($"{column} NOT IN @{column}NotValues");
            parameters.Add($"{column}NotValues", excluded);
        }
    }

    private static void AddPersonSimpleFlag(List<string> conditions, string column, bool? value)
    {
        if (value is not null) conditions.Add($"{column} = {(value.Value ? "1" : "0")}");
    }

    /// <summary>Актуальный уровень доступа к лицу на DS_person. Параметр: PersonId.</summary>
    public const string SELECT_PersonAccessLevel = """
        SELECT dbo.fn_Лица_УровеньДоступа(@PersonId) AS AccessLevel -- 0–4, см. PersonAccessLevel
        """;

    /// <summary>Уровень и проверенность лица на DS_person без полей досье. Параметр: PersonId.</summary>
    public const string SELECT_PersonAccessSnapshot = """
        SELECT p.КодЛица AS PersonId, -- идентификатор лица
               p.Проверено AS Verified, -- актуальная проверенность для выбора порога
               p.ТипЛица AS PersonType, -- фактический вид лица для Natural
               p.КодБизнесПроекта AS BusinessProjectId, -- исходный проект перед изменением
               dbo.fn_Лица_УровеньДоступа(p.КодЛица) AS AccessLevel -- 0–4, см. PersonAccessLevel
        FROM dbo.vwЛица p
        WHERE p.КодЛица = @PersonId
        """;

    /// <summary>Снимок прав и скрытых полей лица под UPDLOCK/HOLDLOCK для записи карточки. Параметры: PersonId, CardId.</summary>
    internal const string SELECT_PersonCardAccessSnapshot = """
        SELECT p.КодЛица AS PersonId, -- идентификатор лица
               p.Проверено AS Verified, -- актуальная проверенность
               p.ТипЛица AS PersonType, -- фактический вид лица
               p.КодБизнесПроекта AS BusinessProjectId, -- актуальный бизнес-проект
               dbo.fn_Лица_УровеньДоступа(p.КодЛица) AS AccessLevel, -- 0–4, см. PersonAccessLevel
               p.Кличка AS Nickname, -- актуальный псевдоним
               p.КодТерритории AS TerritoryId, -- актуальная территория
               p.ИНН AS Inn, -- актуальный ИНН
               p.ОГРН AS Ogrn, -- актуальный ОГРН
               p.ОКПО AS Okpo, -- актуальный ОКПО
               p.ДатаРождения AS Birthday, -- актуальная дата рождения
               p.Примечание AS Comment, -- актуальное примечание
               p.БИК AS Bik, p.SWIFT AS Swift, p.КорСчет AS CorrespondentAccount, p.БИКРКЦ AS RkcBik
        FROM dbo.vwЛица p WITH (UPDLOCK,HOLDLOCK)
        WHERE p.КодЛица = @PersonId
          AND (@CardId=0 OR EXISTS (SELECT 1 FROM dbo.vwКарточкиФизЛиц c
                    WHERE c.КодКарточкиФизЛица=@CardId AND c.КодЛица=p.КодЛица)
               OR EXISTS (SELECT 1 FROM dbo.vwКарточкиЮрЛиц c
                    WHERE c.КодКарточкиЮрЛица=@CardId AND c.КодЛица=p.КодЛица))
        """;

    /// <summary>Актуальные поля лица для Verified под блокировкой в той же транзакции.</summary>
    internal const string SELECT_PersonVerificationCurrent = """
        SELECT p.КодЛица AS PersonId, p.ТипЛица AS PersonType,
               dbo.fn_Лица_УровеньДоступа(p.КодЛица) AS AccessLevel,
               p.Кличка AS Nickname, p.КодБизнесПроекта AS BusinessProjectId, p.КодТерритории AS TerritoryId,
               p.Проверено AS Verified, p.ИНН AS Inn, p.ОГРН AS Ogrn, p.ОКПО AS Okpo,
               p.ДатаРождения AS Birthday, p.Примечание AS Comment, p.ГосОрганизация AS IsStateOrganization,
               p.БИК AS Bik, p.КорСчет AS CorrespondentAccount, p.БИКРКЦ AS RkcBik, p.SWIFT AS Swift
        FROM dbo.vwЛица p WITH (UPDLOCK,HOLDLOCK)
        WHERE p.КодЛица=@PersonId AND p.ТипЛица=@PersonType
        """;

    /// <summary>Личные настройки Persons на DS_user с приоритетом значения CLID.</summary>
    public const string SELECT_PersonPreferences = """
        SELECT p.Параметр AS Name, ISNULL(s.Значение,p.ЗначениеПоУмолчанию) AS Value
        FROM dbo.НастройкиПараметры p
        LEFT JOIN dbo.vwНастройки s ON s.Параметр=p.Параметр
          AND s.КодНастройкиКлиента IN (0,@Clid) AND s.КодНастройкиОбщей=0
        WHERE p.Параметр IN ('PersonDSectionsJ','PersonDSectionsN','PersonChange','PersonDateOld','PersonPageSize',
                             'PersonWhereSearch','PersonHowSearch','PersonType','PersonCheck','PersonOPForma',
                             'PersonSubThemes','PersonBProject','PersonSubBProject','PersonAllBProject',
                             'PersonUsers','PersonThemes','PersonTUnion','PersonLink','PersonLinkType',
                             'PersonForSend','PersonAdvSearch','PersonArea','PersonValidAt','PersonEmployee')
        ORDER BY p.Параметр, s.КодНастройкиКлиента
        """;

    /// <summary>Одно разрешённое значение настройки; upsert и автор вычисляются в БД.</summary>
    public const string INSERT_PersonPreference = """
        INSERT dbo.vwНастройки (КодНастройкиКлиента,КодНастройкиОбщей,Параметр,Значение)
        VALUES (@Clid,0,@Name,@Value)
        """;

    internal const string SELECT_ResourcePreferences = """
        SELECT p.Параметр AS Name, ISNULL(s.Значение,p.ЗначениеПоУмолчанию) AS Value
        FROM dbo.НастройкиПараметры p
        LEFT JOIN dbo.vwНастройки s ON s.Параметр=p.Параметр
          AND s.КодНастройкиКлиента IN (0,@Clid) AND s.КодНастройкиОбщей=0
        WHERE p.Параметр IN ('ResourceHowSearch','ResourceOrgList','ResourceOrgCriteria')
        ORDER BY s.КодНастройкиКлиента
        """;

    /// <summary>Базовые поля NestedSet. Загрузка с ограничениями выполняется через источник данных.</summary>
    public const string SELECT_ResourceTree = """
        SELECT КодРесурса AS Id, РесурсРус AS Name, РесурсРус AS QuickText, РесурсЛат AS LatinName, Parent, L, R
        FROM dbo.Ресурсы
        """;

    // Запись только через то же представление, что в V3. Не используем служебную личность вместо сотрудника.
    internal const string UPDATE_ResourcePosition = """
        SET XACT_ABORT ON;
        BEGIN TRY
            BEGIN TRANSACTION;
            DECLARE @l int, @r int, @old int, @destL int, @destR int, @parent int, @position int;
            SELECT @l=L,@r=R,@old=Parent FROM dbo.Ресурсы WITH (UPDLOCK,HOLDLOCK) WHERE КодРесурса=@Id;
            SELECT @destL=L,@destR=R,@parent=Parent FROM dbo.Ресурсы WITH (UPDLOCK,HOLDLOCK) WHERE КодРесурса=@Target;
            IF @old IS NULL OR @l IS NULL OR @destL IS NULL OR @l<>@ExpectedLeft OR @r<>@ExpectedRight
              OR @old<>@OldParent OR @destL<>@TargetLeft OR @destR<>@TargetRight
              OR @destL BETWEEN @l AND @r OR (@Reorder=1 AND (@parent IS NULL OR @parent<>@old))
            BEGIN ROLLBACK TRANSACTION; SELECT 0; RETURN; END;
            IF @Reorder=0 SET @parent=@Target;
            -- Проверяем прямые и наследуемые права сотрудника формы на обе ветви.
            IF EXISTS (
                SELECT 1 FROM dbo.Ресурсы r
                WHERE r.КодРесурса IN (@Id, @parent) AND NOT EXISTS (
                    SELECT 1 FROM dbo.ПраваРесурсы p WITH (HOLDLOCK)
                    JOIN dbo.Ресурсы a ON a.КодРесурса=p.КодРесурса
                    WHERE p.КодСотрудника=@Actor AND a.L<=r.L AND a.R>=r.R))
            BEGIN ROLLBACK TRANSACTION; SELECT -1; RETURN; END;
            IF NOT EXISTS(SELECT 1 FROM dbo.vwРесурсыТекущегоСотрудника_Редактирование WHERE КодРесурса=@Id)
              OR NOT EXISTS(SELECT 1 FROM dbo.vwРесурсыТекущегоСотрудника_Редактирование WHERE КодРесурса=@parent)
            BEGIN ROLLBACK TRANSACTION; SELECT -1; RETURN; END;
            IF @Reorder=1
            BEGIN
                SET @position=@destL;
                UPDATE dbo.vwРесурсыТекущегоСотрудника_Редактирование SET L=@position WHERE КодРесурса=@Id;
            END
            ELSE
                UPDATE dbo.vwРесурсыТекущегоСотрудника_Редактирование SET Parent=@parent WHERE КодРесурса=@Id;
            IF @@ROWCOUNT<>1 OR NOT EXISTS(
                SELECT 1 FROM dbo.Ресурсы s JOIN dbo.Ресурсы p ON p.КодРесурса=s.Parent
                WHERE s.КодРесурса=@Id AND s.Parent=@parent AND p.L<s.L AND p.R>s.R
                AND (@Reorder=0 OR s.L<>@l))
            BEGIN ROLLBACK TRANSACTION; SELECT 0; RETURN; END;
            COMMIT TRANSACTION;
            SELECT 1;
        END TRY
        BEGIN CATCH
            IF @@TRANCOUNT>0 ROLLBACK TRANSACTION;
            DECLARE @msg nvarchar(2048);
            SET @msg=ERROR_MESSAGE();
            RAISERROR(N'%s',16,1,@msg);
        END CATCH
        """;

    // Справочник ресурсов. Общая область для уровней, поиска и повторной проверки выбора.
    private const string ResourceBranches = """
        DECLARE @branches TABLE (Id int, Mode int, L int, R int);
        DECLARE @rxml xml = CONVERT(xml,@Roots);
        INSERT INTO @branches
        SELECT r.КодРесурса, x.n.value('@mode','int'), r.L, r.R
        FROM @rxml.nodes('/r') x(n)
        JOIN dbo.Ресурсы r ON r.КодРесурса=x.n.value('@id','int');
        """;

    private const string ResourceArea = ResourceBranches + """

        IF @@ROWCOUNT<>@RootCount
        BEGIN SELECT -1 AS Id RETURN END;
        DECLARE @companies TABLE (Id int PRIMARY KEY);
        DECLARE @pxml xml = CONVERT(xml,@People);
        INSERT INTO @companies SELECT p.n.value('@id','int') FROM @pxml.nodes('/p') p(n);

        """;

    private const string ResourceScopePredicate = """
        (@RootCount=0 OR EXISTS (SELECT 1 FROM @branches a WHERE
          (a.Mode IN (16,18) AND r.L>=a.L AND r.R<=a.R)
          OR (a.Mode IN (2,34) AND r.КодРесурса=a.Id)
          OR (a.Mode IN (32,34) AND r.Parent=a.Id)))
        """;

    private const string ResourcePersonPredicate = """
        (@Enabled=0 OR
          (@PersonCount=0 AND NOT EXISTS(SELECT 1 FROM dbo.РесурсыЛица o WHERE o.КодРесурса=r.КодРесурса))
          OR (@PersonCount>0 AND
              (SELECT COUNT(DISTINCT o.КодЛица) FROM dbo.РесурсыЛица o JOIN @companies a ON a.Id=o.КодЛица
               WHERE o.КодРесурса=r.КодРесурса)>=CASE WHEN @MatchAll=1 THEN @PersonCount ELSE 1 END))
        """;

    // Ключ и оба строгих порога из CheckDublicate в Resource.aspx.cs.
    internal static readonly string SELECT_ResourceDuplicates = ResourceArea + $"""
        DECLARE @key varchar(500), @ru varchar(250)=CONVERT(varchar(250),@Name),
                @en varchar(250)=CONVERT(varchar(250),@Latin);
        IF CONVERT(nvarchar(250),@ru) COLLATE Latin1_General_BIN2 <> @Name COLLATE Latin1_General_BIN2
           OR CONVERT(nvarchar(250),@en) COLLATE Latin1_General_BIN2 <> @Latin COLLATE Latin1_General_BIN2
        BEGIN SELECT -2 Id; RETURN; END;
        SET @key=' '+Инвентаризация.dbo.fn_SplitWords(Инвентаризация.dbo.fn_ReplaceRusLat(@ru))
                 +' '+Инвентаризация.dbo.fn_SplitWords(Инвентаризация.dbo.fn_ReplaceRusLat(@en));
        SELECT r.КодРесурса Id,r.РесурсРус Name,r.РесурсЛат LatinName,d.Distance
        FROM dbo.Ресурсы r
        CROSS APPLY (SELECT LTRIM(RTRIM(r.РесурсRL)) Caption) n
        CROSS APPLY (SELECT dbo.fn_StrLEVENSHTEIN(n.Caption,@key) Distance) d
        WHERE r.КодРесурса<>@Exclude AND ABS(LEN(n.Caption)-LEN(@key))<3 AND d.Distance<3
          AND {ResourceScopePredicate} AND {ResourcePersonPredicate}
        ORDER BY d.Distance,r.РесурсРус,r.КодРесурса
        """;

    internal const string SELECT_ResourceExportKind = """
        SELECT CASE WHEN EXISTS(SELECT 1 FROM dbo.Ресурсы root
          WHERE root.КодРесурса=1 AND r.L>root.L AND r.R<root.R) THEN 4 ELSE 7 END
        FROM dbo.Ресурсы r WHERE r.КодРесурса=@Id
        """;

    internal const string SELECT_ResourceEmployees = """
        SELECT TOP (@Limit) КодСотрудника AS Id, Сотрудник AS Name FROM dbo.Сотрудники
        WHERE Login<>'' AND AccountDisabled IS NOT NULL AND
          ((@Id IS NOT NULL AND КодСотрудника=@Id) OR (@Id IS NULL AND Сотрудник LIKE N'%'+@Text+N'%'))
        ORDER BY Сотрудник,КодСотрудника
        """;

    internal const string SELECT_ResourceGrantSnapshot = """
        SELECT p.КодСотрудника EmployeeId, p.КодРесурса ResourceId, CAST(p.МожетДаватьПрава AS bit) Admin,
               p.Изменил AS EditorId, p.Изменено AS Edited
        FROM dbo.ПраваРесурсы p JOIN dbo.Ресурсы a ON a.КодРесурса=p.КодРесурса
        JOIN dbo.Ресурсы r ON a.L<=r.L AND a.R>=r.R WHERE r.КодРесурса=@Id
        """;

    internal const string SELECT_ResourceExcise = """
        SELECT КодВидаПодакцизногоТовара Id,
            CONVERT(nvarchar(16),КодВидаПодакцизногоТовара)+N' '+ВидПодакцизногоТовара Name
        FROM dbo.ВидыПодакцизныхТоваров
        ORDER BY CASE WHEN КодВидаПодакцизногоТовара>=600 THEN 0 ELSE 1 END, КодВидаПодакцизногоТовара
        """;

    internal const string SELECT_ResourceUnits = """
        SELECT КодЕдиницыИзмерения Id, ЕдиницаРус Name, Описание Description, CONVERT(nvarchar(32),КодОКЕИ) Okei
        FROM dbo.ЕдиницыИзмерения ORDER BY ЕдиницаРус, КодЕдиницыИзмерения
        """;

    internal const string SELECT_ResourceExtraUnits = """
        SELECT e.КодЕдиницыИзмеренияДополнительной Id, e.КодЕдиницыИзмерения UnitId, u.ЕдиницаРус Name, e.КоличествоЕдиниц Amount,
               e.КоличествоЕдиницОсновных Equivalent, e.Точность Scale, e.МассаБрутто Gross, e.Коэффициент Coefficient
        FROM dbo.ЕдиницыИзмеренияДополнительные e LEFT JOIN dbo.ЕдиницыИзмерения u ON u.КодЕдиницыИзмерения=e.КодЕдиницыИзмерения
        WHERE e.КодРесурса=@Id ORDER BY e.КодЕдиницыИзмеренияДополнительной
        """;

    internal const string SELECT_ResourceTypes = """
        SELECT t.КодТипаРесурса Id, t.ТипРесурса Name, c.КодКатегорииТипаРесурса CategoryId, c.КатегорияТипаРесурса Category,
            CAST(CASE WHEN a.КодРесурса IS NULL THEN 0 ELSE 1 END AS bit) Direct,
            CAST(CASE WHEN b.КодРесурса IS NULL THEN 0 ELSE 1 END AS bit) Inherited
        FROM dbo.Ресурсы r CROSS JOIN dbo.ТипыРесурсов t
        JOIN dbo.КатегорииТиповРесурсов c ON c.КодКатегорииТипаРесурса=t.КодКатегорииТипаРесурса
        LEFT JOIN dbo.РесурсыТипыРесурсов a ON a.КодРесурса=r.КодРесурса AND a.КодТипаРесурса=t.КодТипаРесурса
        LEFT JOIN dbo.РесурсыТипыРесурсов b ON b.КодРесурса=r.Parent AND b.КодТипаРесурса=t.КодТипаРесурса
        WHERE r.КодРесурса=@Id ORDER BY c.КатегорияТипаРесурса, t.ТипРесурса
        """;

    internal const string UPDATE_ResourceType = """
        SET XACT_ABORT ON;
        BEGIN TRANSACTION;
        IF NOT EXISTS (SELECT 1 FROM dbo.vwРесурсыТекущегоСотрудника_Редактирование WHERE КодРесурса=@Id)
        BEGIN ROLLBACK TRANSACTION; SELECT 0; RETURN; END;
        IF @Add=1
          INSERT dbo.РесурсыТипыРесурсов(КодРесурса,КодТипаРесурса)
          SELECT @Id,@TypeId FROM dbo.Ресурсы r WHERE r.КодРесурса=@Id AND NOT EXISTS (
            SELECT 1 FROM dbo.РесурсыТипыРесурсов WITH(UPDLOCK,HOLDLOCK)
            WHERE КодРесурса IN (@Id,r.Parent) AND КодТипаРесурса=@TypeId)
            AND EXISTS (SELECT 1 FROM dbo.ТипыРесурсов candidate WHERE candidate.КодТипаРесурса=@TypeId AND NOT EXISTS (
              SELECT 1 FROM dbo.РесурсыТипыРесурсов existing WITH(UPDLOCK,HOLDLOCK)
              JOIN dbo.ТипыРесурсов t ON t.КодТипаРесурса=existing.КодТипаРесурса
              WHERE existing.КодРесурса=@Id AND t.КодКатегорииТипаРесурса<>candidate.КодКатегорииТипаРесурса));
        ELSE
          DELETE FROM dbo.РесурсыТипыРесурсов WHERE КодРесурса=@Id AND КодТипаРесурса=@TypeId;
        IF @@ROWCOUNT<>1 BEGIN ROLLBACK TRANSACTION; SELECT 0; RETURN; END;
        COMMIT TRANSACTION; SELECT 1;
        """;

    internal const string SELECT_ResourcePeople = """
        SELECT a.КодРесурсаЛица Id,a.КодЛица PersonId,p.Кличка Name,a.Точность Scale
        FROM dbo.РесурсыЛица a JOIN dbo.vwЛица p ON a.КодЛица=p.КодЛица
        WHERE a.КодРесурса=@Id ORDER BY p.Кличка,a.КодРесурсаЛица
        """;

    internal const string UPDATE_ResourcePersonScale = """
        UPDATE a SET Точность=@Scale, Изменил=@Actor, Изменено=GETUTCDATE()
        FROM dbo.РесурсыЛица a
        WHERE a.КодРесурса=@Id AND a.КодРесурсаЛица=@Link AND a.КодЛица=@Person
          AND (a.Точность=@Original OR (a.Точность IS NULL AND @Original IS NULL))
          AND EXISTS(SELECT 1 FROM dbo.vwРесурсыТекущегоСотрудника_Редактирование WHERE КодРесурса=@Id);
        SELECT @@ROWCOUNT;
        """;

    private const string ResourceFields = """
        CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.Валюты v WHERE v.КодВалюты=r.КодРесурса) THEN 1 ELSE 0 END AS bit) AS Currency,
        r.РесурсЛат AS LatinName, r.КодЕдиницыИзмерения AS UnitId, r.Точность AS Scale,
        r.СпецНДС AS SpecialVat, r.КодВидаПодакцизногоТовара AS ExciseId, r.Изменено AS ChangedAt, r.Изменил AS ChangedBy,
        CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.vwРесурсыТекущегоСотрудника_Редактирование e
             WHERE e.КодРесурса=r.КодРесурса) THEN 1 ELSE 0 END AS bit) AS Editable
        """;

    internal const string SELECT_ResourceCard = ResourceArea + $"""
        SELECT r.КодРесурса AS Id, r.Parent, r.РесурсРус AS Name, {ResourceFields}
        FROM dbo.Ресурсы r WHERE r.КодРесурса=@Id AND {ResourceScopePredicate}
        """;

    internal const string SELECT_ResourceParents = ResourceArea + $"""
        SELECT TOP (@Limit) r.КодРесурса Id, r.РесурсРус Name
        FROM dbo.Ресурсы r
        WHERE {ResourceScopePredicate} AND (@Id IS NULL OR r.КодРесурса=@Id)
          AND (@Search=N'' OR CHARINDEX(@Search,r.РесурсРус)>0 OR CONVERT(nvarchar(12),r.КодРесурса)=@Search)
          AND NOT EXISTS(SELECT 1 FROM dbo.Ресурсы self WHERE self.КодРесурса=@Exclude AND r.L BETWEEN self.L AND self.R)
        ORDER BY r.РесурсРус,r.КодРесурса
        """;

    private const string ResourceChanges = """
          IF @Rights IS NOT NULL
          BEGIN
            DECLARE @doc xml=CONVERT(xml,@Rights);
            DECLARE @before TABLE (Person int, ResourceId int, IsAdmin bit, PRIMARY KEY(Person,ResourceId));
            DECLARE @diff TABLE (Person int PRIMARY KEY, Flag int);
            INSERT @before SELECT n.value('@id','int'),n.value('@source','int'),n.value('@admin','bit')
                FROM @doc.nodes('/rights/old') x(n);
            INSERT @diff SELECT n.value('@id','int'),n.value('@flag','int') FROM @doc.nodes('/rights/change') x(n);
            DECLARE @actual TABLE (Person int, ResourceId int, IsAdmin bit);
            INSERT @actual SELECT p.КодСотрудника,p.КодРесурса,p.МожетДаватьПрава
              FROM dbo.ПраваРесурсы p WITH(UPDLOCK,HOLDLOCK) JOIN dbo.Ресурсы a WITH(HOLDLOCK) ON a.КодРесурса=p.КодРесурса
              JOIN dbo.Ресурсы r ON a.L<=r.L AND a.R>=r.R WHERE r.КодРесурса=@Source;
            IF @Create=1 OR @Move=1 OR NOT EXISTS(SELECT 1 FROM @actual WHERE Person=@Actor AND IsAdmin=1)
               OR EXISTS(SELECT * FROM @actual EXCEPT SELECT * FROM @before)
               OR EXISTS(SELECT * FROM @before EXCEPT SELECT * FROM @actual)
               OR EXISTS(SELECT 1 FROM @diff WHERE Person=@Actor OR Person<=0 OR Flag NOT IN(-1,0,1))
               OR EXISTS(SELECT 1 FROM @diff d WHERE NOT EXISTS(SELECT 1 FROM @actual a WHERE a.Person=d.Person AND a.ResourceId=@Source)
                  AND (d.Flag=-1 OR EXISTS(SELECT 1 FROM @actual a WHERE a.Person=d.Person)))
            BEGIN ROLLBACK TRANSACTION; RETURN; END;
            DELETE p FROM dbo.ПраваРесурсы p JOIN @diff d ON d.Person=p.КодСотрудника
              WHERE p.КодРесурса=@Source AND d.Flag=-1;
            UPDATE p SET МожетДаватьПрава=d.Flag, Изменил=@Actor, Изменено=GETUTCDATE()
              FROM dbo.ПраваРесурсы p JOIN @diff d ON d.Person=p.КодСотрудника
              WHERE p.КодРесурса=@Source AND d.Flag>=0;
            INSERT dbo.ПраваРесурсы(КодРесурса,КодСотрудника,МожетДаватьПрава,Изменил,Изменено)
              SELECT @Source,d.Person,d.Flag,@Actor,GETUTCDATE() FROM @diff d WHERE d.Flag>=0
              AND NOT EXISTS(SELECT 1 FROM @actual a WHERE a.Person=d.Person AND a.ResourceId=@Source);
            IF EXISTS (
              SELECT 1 FROM @diff d LEFT JOIN dbo.ПраваРесурсы p
                ON p.КодРесурса=@Source AND p.КодСотрудника=d.Person
              WHERE (d.Flag=-1 AND p.КодСотрудника IS NOT NULL)
                 OR (d.Flag>=0 AND (p.КодСотрудника IS NULL OR p.МожетДаватьПрава<>d.Flag)))
            BEGIN ROLLBACK TRANSACTION; RETURN; END;
          END;
          IF @Scales IS NOT NULL
          BEGIN
            DECLARE @links xml=CONVERT(xml,@Scales);
            DECLARE @edits TABLE (LinkId int PRIMARY KEY, PersonId int, OldScale int, NewScale int, UniquePerson bit);
            INSERT @edits SELECT n.value('@id','int'),n.value('@person','int'),n.value('@old','int'),
              n.value('@scale','int'),n.value('@unique','bit') FROM @links.nodes('/links/change') x(n);
            DECLARE @expected int=(SELECT COUNT(*) FROM @edits);
            IF @Create=1 OR @expected=0 OR EXISTS (SELECT 1 FROM @edits WHERE NewScale NOT BETWEEN 0 AND 8)
              OR EXISTS(SELECT 1 FROM @edits x WHERE x.UniquePerson=1 AND
                (SELECT COUNT(*) FROM dbo.РесурсыЛица WITH(UPDLOCK,HOLDLOCK)
                 WHERE КодРесурса=@Source AND КодЛица=x.PersonId)<>1)
            BEGIN ROLLBACK TRANSACTION; RETURN; END;
            UPDATE a SET Точность=x.NewScale,Изменил=@Actor,Изменено=GETUTCDATE()
            FROM dbo.РесурсыЛица a JOIN @edits x ON x.LinkId=a.КодРесурсаЛица AND x.PersonId=a.КодЛица
            WHERE a.КодРесурса=@Source AND (a.Точность=x.OldScale OR (x.OldScale=-1 AND a.Точность IS NULL));
            IF @@ROWCOUNT<>@expected OR EXISTS (
              SELECT LinkId,PersonId,NewScale FROM @edits EXCEPT
              SELECT КодРесурсаЛица,КодЛица,Точность FROM dbo.РесурсыЛица WHERE КодРесурса=@Source)
            BEGIN ROLLBACK TRANSACTION; RETURN; END;
          END;
        """;

    // Изолированная команда вкладки не изменяет реквизиты самого ресурса.
    internal const string SAVE_ResourceLinks = $"""
        SET XACT_ABORT ON;
        BEGIN TRY
          BEGIN TRANSACTION;
          DECLARE @Create bit=0, @Move bit=0;
          IF @Actor<=0 OR NOT EXISTS(SELECT 1 FROM dbo.Ресурсы r WITH(UPDLOCK,HOLDLOCK)
              JOIN dbo.vwРесурсыТекущегоСотрудника_Редактирование e ON e.КодРесурса=r.КодРесурса
              WHERE r.КодРесурса=@Source)
          BEGIN ROLLBACK TRANSACTION; RETURN; END;
          {ResourceChanges}
          COMMIT TRANSACTION;
          SELECT 1;
        END TRY
        BEGIN CATCH
          IF @@TRANCOUNT>0 ROLLBACK TRANSACTION;
          DECLARE @message nvarchar(2048)=ERROR_MESSAGE();
          RAISERROR(N'%s',16,1,@message);
        END CATCH
        """;

    // Изменение проверяет версию, родителя и право повторно в той же транзакции.
    internal const string SAVE_ResourceCard = $"""
        SET XACT_ABORT ON;
        BEGIN TRY
          BEGIN TRANSACTION;
          DECLARE @key int; DECLARE @ids TABLE(Id int);
          {ResourceBranches}
          IF @@ROWCOUNT<>@RootCount
          BEGIN ROLLBACK TRANSACTION; RETURN; END;
          IF @RootCount>0 AND (@Move=1 OR @Create=1) AND NOT EXISTS(
            SELECT 1 FROM dbo.Ресурсы r WITH(UPDLOCK,HOLDLOCK)
            WHERE r.КодРесурса=@Parent AND {ResourceScopePredicate})
          BEGIN ROLLBACK TRANSACTION; RETURN; END;
          IF NOT EXISTS (SELECT 1 FROM dbo.Ресурсы r WITH (UPDLOCK,HOLDLOCK)
             JOIN dbo.vwРесурсыТекущегоСотрудника_Редактирование e ON e.КодРесурса=r.КодРесурса
             WHERE r.КодРесурса=@Source AND {ResourceScopePredicate} AND (r.Изменено=@Stamp OR (r.Изменено IS NULL AND @Stamp IS NULL))
             AND ISNULL(r.Parent,0)=ISNULL(@OriginalParent,0) AND r.РесурсРус=@OriginalName)
          BEGIN ROLLBACK TRANSACTION; RETURN; END;
          IF @Unit IS NOT NULL AND NOT EXISTS(SELECT 1 FROM dbo.ЕдиницыИзмерения WHERE КодЕдиницыИзмерения=@Unit)
             OR @Excise IS NOT NULL AND NOT EXISTS(SELECT 1 FROM dbo.ВидыПодакцизныхТоваров WHERE КодВидаПодакцизногоТовара=@Excise)
          BEGIN ROLLBACK TRANSACTION; RETURN; END;
          IF @Move=1 AND NOT EXISTS (
              SELECT 1 FROM dbo.Ресурсы p WITH(UPDLOCK,HOLDLOCK)
              JOIN dbo.Ресурсы s ON s.КодРесурса=@Source
              JOIN dbo.vwРесурсыТекущегоСотрудника_Редактирование v ON v.КодРесурса=p.КодРесурса
              WHERE p.КодРесурса=@Parent AND (@Create=1 OR p.L NOT BETWEEN s.L AND s.R))
          BEGIN ROLLBACK TRANSACTION; RETURN; END;
          DECLARE @units TABLE (Prior bit, Id int, UnitId int, Digits int, Amount decimal(18,4),
            Equivalent decimal(18,4), Gross decimal(18,3), PRIMARY KEY(Prior, Id));
          IF @UnitChanges IS NOT NULL
          BEGIN
            DECLARE @unitXml xml = CONVERT(xml,@UnitChanges);
            INSERT @units
              SELECT CASE WHEN n.value('local-name(.)','nvarchar(10)')='old' THEN 1 ELSE 0 END,
                 n.value('@id','int'), n.value('@unit','int'), NULLIF(n.value('@scale','int'),-1),
                 n.value('@amount','decimal(18,4)'), n.value('@equivalent','decimal(18,4)'),
                 NULLIF(n.value('@gross','decimal(18,3)'),-1)
              FROM @unitXml.nodes('/units/*') x(n);
            IF EXISTS (SELECT 1 FROM @units u WHERE Prior=0 AND
              (@Unit IS NULL OR NOT EXISTS(SELECT 1 FROM dbo.ЕдиницыИзмерения WHERE КодЕдиницыИзмерения=u.UnitId)))
            BEGIN ROLLBACK TRANSACTION; RETURN; END;
            IF @Create=0 OR @Copy=1
            BEGIN
              IF (SELECT COUNT(*) FROM @units WHERE Prior=1) <>
                 (SELECT COUNT(*) FROM dbo.ЕдиницыИзмеренияДополнительные WITH(UPDLOCK,HOLDLOCK) WHERE КодРесурса=@Source)
                 OR EXISTS (SELECT Id,UnitId,Digits,Amount,Equivalent,Gross FROM @units WHERE Prior=1
                    EXCEPT SELECT КодЕдиницыИзмеренияДополнительной,КодЕдиницыИзмерения,Точность,КоличествоЕдиниц,
                       КоличествоЕдиницОсновных,МассаБрутто FROM dbo.ЕдиницыИзмеренияДополнительные WHERE КодРесурса=@Source)
              BEGIN ROLLBACK TRANSACTION; RETURN; END;
            END;
            IF @Create=0
              DELETE u FROM dbo.vwЕдиницыИзмеренияДополнительные u WHERE u.КодРесурса=@Source
                AND NOT EXISTS (SELECT 1 FROM @units WHERE Prior=0 AND Id=u.КодЕдиницыИзмеренияДополнительной);
          END;
          IF @ChangeUnit=1 AND (@Copy=0 OR @UnitChanges IS NULL) AND EXISTS(SELECT 1 FROM dbo.ЕдиницыИзмеренияДополнительные WITH (UPDLOCK,HOLDLOCK) WHERE КодРесурса=@Source)
          BEGIN ROLLBACK TRANSACTION; RETURN; END;
          {ResourceChanges}
          IF @Create=1
          BEGIN
            IF @Parent IS NULL OR NOT EXISTS (SELECT 1 FROM dbo.vwРесурсыТекущегоСотрудника_Редактирование WHERE КодРесурса=@Parent)
            BEGIN ROLLBACK TRANSACTION; RETURN; END;
            INSERT dbo.vwРесурсыТекущегоСотрудника_Редактирование
              (Parent,РесурсРус,РесурсЛат,РесурсRL,КодЕдиницыИзмерения,Точность,СпецНДС,КодВидаПодакцизногоТовара,Изменил,Изменено)
            OUTPUT inserted.КодРесурса INTO @ids
            VALUES (@Parent,@Name,@Latin,@Name+N' '+@Latin,@Unit,@Scale,@Vat,@Excise,@Actor,GETUTCDATE());
            SELECT @key=Id FROM @ids;
            IF @Copy=1 AND @UnitChanges IS NULL
              INSERT dbo.vwЕдиницыИзмеренияДополнительные
                (КодРесурса,КодЕдиницыИзмерения,Точность,КоличествоЕдиниц,КоличествоЕдиницОсновных,МассаБрутто,Изменил,Изменено)
              SELECT @key,КодЕдиницыИзмерения,Точность,КоличествоЕдиниц,КоличествоЕдиницОсновных,МассаБрутто,@Actor,GETUTCDATE()
              FROM dbo.ЕдиницыИзмеренияДополнительные WHERE КодРесурса=@Source;
          END
          ELSE
          BEGIN
            SET @key=@Source;
            IF @Move=1 UPDATE dbo.vwРесурсыТекущегоСотрудника_Редактирование SET Parent=@Parent WHERE КодРесурса=@Source;
            UPDATE dbo.vwРесурсыТекущегоСотрудника_Редактирование
            SET РесурсРус=@Name,РесурсЛат=@Latin,РесурсRL=@Name+N' '+@Latin,Точность=@Scale,
                КодЕдиницыИзмерения=@Unit,СпецНДС=@Vat,КодВидаПодакцизногоТовара=@Excise,
                Изменил=@Actor,Изменено=GETUTCDATE() WHERE КодРесурса=@key;
            IF @@ROWCOUNT<>1 BEGIN ROLLBACK TRANSACTION; RETURN; END;
          END;
          IF @UnitChanges IS NOT NULL
          BEGIN
            IF @Create=0
              UPDATE u SET КодЕдиницыИзмерения=v.UnitId, Точность=v.Digits, КоличествоЕдиниц=v.Amount,
                КоличествоЕдиницОсновных=v.Equivalent, МассаБрутто=v.Gross, Изменил=@Actor, Изменено=GETUTCDATE()
              FROM dbo.vwЕдиницыИзмеренияДополнительные u
              JOIN @units v ON v.Id=u.КодЕдиницыИзмеренияДополнительной AND v.Prior=0
              WHERE u.КодРесурса=@key AND EXISTS (
                SELECT v.UnitId,v.Digits,v.Amount,v.Equivalent,v.Gross
                EXCEPT SELECT UnitId,Digits,Amount,Equivalent,Gross FROM @units WHERE Id=v.Id AND Prior=1);
            INSERT dbo.vwЕдиницыИзмеренияДополнительные
                (КодРесурса,КодЕдиницыИзмерения,Точность,КоличествоЕдиниц,КоличествоЕдиницОсновных,МассаБрутто,Изменил,Изменено)
              SELECT @key,UnitId,Digits,Amount,Equivalent,Gross,@Actor,GETUTCDATE()
              FROM @units WHERE Prior=0 AND (@Create=1 OR Id<0);
            IF EXISTS(SELECT UnitId,Digits,Amount,Equivalent,Gross,COUNT(*) FROM @units WHERE Prior=0
                      GROUP BY UnitId,Digits,Amount,Equivalent,Gross
                      EXCEPT SELECT КодЕдиницыИзмерения,Точность,КоличествоЕдиниц,КоличествоЕдиницОсновных,МассаБрутто,COUNT(*)
                      FROM dbo.ЕдиницыИзмеренияДополнительные WHERE КодРесурса=@key
                      GROUP BY КодЕдиницыИзмерения,Точность,КоличествоЕдиниц,КоличествоЕдиницОсновных,МассаБрутто)
              OR (SELECT COUNT(*) FROM @units WHERE Prior=0) <>
                 (SELECT COUNT(*) FROM dbo.ЕдиницыИзмеренияДополнительные WHERE КодРесурса=@key)
            BEGIN ROLLBACK TRANSACTION; RETURN; END;
          END;
          IF NOT EXISTS(SELECT 1 FROM dbo.Ресурсы WHERE КодРесурса=@key AND РесурсРус=@Name
             AND ISNULL(РесурсЛат,N'')=@Latin AND Точность=@Scale AND ISNULL(Parent,0)=ISNULL(@Parent,0)
             AND ISNULL(КодЕдиницыИзмерения,0)=ISNULL(@Unit,0) AND ISNULL(КодВидаПодакцизногоТовара,0)=ISNULL(@Excise,0)
             AND (СпецНДС=@Vat OR (СпецНДС IS NULL AND @Vat IS NULL)))
          BEGIN ROLLBACK TRANSACTION; RETURN; END;
          SELECT r.КодРесурса AS Id, r.Parent, r.РесурсРус AS Name, {ResourceFields}
          FROM dbo.Ресурсы r WHERE r.КодРесурса=@key;
          COMMIT TRANSACTION;
        END TRY
        BEGIN CATCH
          IF @@TRANCOUNT>0 ROLLBACK TRANSACTION;
          DECLARE @error nvarchar(2048)=ERROR_MESSAGE();
          RAISERROR(N'%s',16,1,@error);
        END CATCH
        """;

    // Только DS_user. Результат дополнительно сверяется в DS_resource.
    internal const string DELETE_ResourceCard = """
        DECLARE @rc int;
        EXEC @rc=master.dbo.sp_Delete_Ресурс @КодРесурсаУдаляемого=@Id, @КодРесурсаЗамещающего=@Replacement, @Выполнить=1;
        SELECT @rc AS ProcedureStatus;
        """;

    private const string ResourceProjection = """
        r.КодРесурса AS Id, r.РесурсРус AS Name, r.Parent, r.L AS [Left], r.R AS [Right],
        CAST(CASE WHEN r.R>r.L+1 THEN 1 ELSE 0 END AS bit) AS HasChildren
        """;

    // Не читаем соседние уровни. У ограниченной области показываем только верхние из заданных корней.
    internal static readonly string SELECT_ResourceLevel = ResourceArea + $"""
        SELECT r.КодРесурса AS Id, r.РесурсРус AS Name, r.Parent, r.L AS [Left], r.R AS [Right],
               CAST(CASE WHEN (@Enabled=0 AND r.R>r.L+1) OR child.Found=1 THEN 1 ELSE 0 END AS bit) AS HasChildren,
               {ResourceFields}, own.TextMatch
        FROM dbo.Ресурсы r
        CROSS APPLY (SELECT CAST(CASE WHEN {ResourcePersonPredicate} THEN 1 ELSE 0 END AS bit) AS TextMatch) own
        OUTER APPLY (
            SELECT TOP (1) 1 AS Found FROM dbo.Ресурсы d
            WHERE @Enabled=1 AND d.L>r.L AND d.R<r.R
              AND {ResourceScopePredicate.Replace("r.", "d.")}
              AND {ResourcePersonPredicate.Replace("r.", "d.")}
        ) child
        WHERE {ResourceScopePredicate} AND (own.TextMatch=1 OR child.Found=1) AND
          ((@ParentId IS NOT NULL AND r.Parent=@ParentId)
           OR (@ParentId IS NULL AND @RootCount=0 AND r.Parent IS NULL)
           OR (@ParentId IS NULL AND @RootCount>0 AND EXISTS (SELECT 1 FROM @branches a WHERE a.Id=r.КодРесурса)
             AND NOT EXISTS (SELECT 1 FROM @branches a WHERE r.L>a.L AND r.R<a.R)))
          AND (@Restore IS NULL OR @ParentId IS NOT NULL OR EXISTS(
             SELECT 1 FROM dbo.Ресурсы t WHERE t.КодРесурса=@Restore AND t.L>=r.L AND t.R<=r.R))
        ORDER BY r.L OPTION (RECOMPILE)
        """;

    internal static readonly string SELECT_ResourceChoice = ResourceArea + $"""
        SELECT {ResourceProjection}, r.РесурсЛат AS LatinName, CAST(1 AS bit) AS TextMatch
        FROM dbo.Ресурсы r WHERE r.КодРесурса=@Choice AND {ResourceScopePredicate} AND {ResourcePersonPredicate}
        """;

    // Только функции Инвентаризации, поэтому этот запрос выполняется на DS_user.
    internal const string SELECT_ServiceCaption = """
        SELECT ISNULL(РесурсРус,'') FROM dbo.Ресурсы WHERE КодРесурса=@Id
        """;

    // Одна выборка: основная единица и строки упаковок, включая повторные UnitId.
    internal const string SELECT_ServiceFullInfo = """
        SELECT r.КодРесурса Id, r.РесурсРус Name, r.РесурсЛат LatinName, r.Точность Scale,
            CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.Ресурсы p WHERE p.КодРесурса=@Services
                AND p.L<r.L AND p.R>r.R) THEN 1 ELSE 0 END AS bit) IsService,
            u.КодЕдиницыИзмерения UnitId, u.Описание UnitName, u.ЕдиницаРус SymbolRus, u.ЕдиницаЛат SymbolLat,
            e.КодЕдиницыИзмеренияДополнительной ExtraId, e.Точность ExtraScale,
            x.КодЕдиницыИзмерения ExtraUnitId, x.Описание ExtraName, x.ЕдиницаРус ExtraRus, x.ЕдиницаЛат ExtraLat,
            e.Коэффициент Coefficient, e.МассаБрутто Gross, e.КоличествоЕдиниц Amount, e.КоличествоЕдиницОсновных Equivalent
        FROM dbo.Ресурсы r WITH(HOLDLOCK)
        LEFT JOIN dbo.ЕдиницыИзмерения u WITH(HOLDLOCK) ON u.КодЕдиницыИзмерения=r.КодЕдиницыИзмерения
        LEFT JOIN dbo.ЕдиницыИзмеренияДополнительные e WITH(HOLDLOCK) ON e.КодРесурса=r.КодРесурса
        LEFT JOIN dbo.ЕдиницыИзмерения x WITH(HOLDLOCK) ON x.КодЕдиницыИзмерения=e.КодЕдиницыИзмерения
        WHERE r.КодРесурса=@Id
        """;

    internal const string SELECT_ServiceCurrencies = """
        SELECT r.КодРесурса Id, r.РесурсРус Name, u.ЕдиницаРус SymbolRus
        FROM dbo.Валюты v
        INNER JOIN dbo.Ресурсы r ON r.КодРесурса=v.КодВалюты
        INNER JOIN dbo.ЕдиницыИзмерения u ON u.КодЕдиницыИзмерения=r.КодЕдиницыИзмерения
        ORDER BY r.L
        """;

    // У DsoUnit нет ORDER BY. Лимит включает одну строку для showAdvancedSearchRow.
    internal const string SELECT_ServiceUnits = """
        DECLARE @tokens xml=CONVERT(xml,@Words);
        SELECT TOP(51) u.КодЕдиницыИзмерения Id, u.Описание Name, u.ЕдиницаРус SymbolRus, u.ЕдиницаЛат SymbolLat
        FROM dbo.ЕдиницыИзмерения u
        WHERE (@Resource IS NULL OR EXISTS(
             SELECT 1 FROM dbo.Ресурсы r WHERE r.КодРесурса=@Resource
             AND (u.КодЕдиницыИзмерения=r.КодЕдиницыИзмерения OR EXISTS (
                SELECT 1 FROM dbo.ЕдиницыИзмеренияДополнительные e
                WHERE e.КодРесурса=r.КодРесурса AND e.КодЕдиницыИзмерения=u.КодЕдиницыИзмерения))))
          AND (@IdCount=0 OR u.КодЕдиницыИзмерения IN @Ids)
          AND NOT EXISTS (SELECT 1 FROM @tokens.nodes('/w') x(n)
            WHERE CHARINDEX(N' '+x.n.value('(text())[1]','nvarchar(500)'),N' '+ISNULL(u.Описание,N''))=0)
        """;

    internal static readonly string SELECT_ServiceResources = ResourceArea + $"""
        DECLARE @tokens xml=CONVERT(xml,@Words);
        SELECT TOP(13) r.КодРесурса Id, r.РесурсРус Name
        FROM dbo.Ресурсы r
        WHERE {ResourceScopePredicate}
          AND (@IdCount=0 OR r.КодРесурса IN @Ids)
          AND (@Currency=0 OR EXISTS(SELECT 1 FROM dbo.Валюты v WHERE v.КодВалюты=r.КодРесурса))
          AND (@Unused=0 OR NOT EXISTS(SELECT 1 FROM dbo.РесурсыЛица o WHERE o.КодРесурса=r.КодРесурса))
          AND (r.КодРесурса=@Number OR NOT EXISTS (
            SELECT 1 FROM @tokens.nodes('/w') x(n)
            WHERE CHARINDEX(CASE WHEN @Contains=1 THEN N'' ELSE N' ' END+x.n.value('(text())[1]','nvarchar(60)'),
                  N' '+ISNULL(r.РесурсRL,N''))=0))
        ORDER BY r.L
        """;

    internal const string SELECT_ResourceWords = """
        DECLARE @tokens xml = CONVERT(xml, @Words);
        SELECT dbo.fn_ReplaceRusLat(dbo.fn_ReplaceKeySymbols(
            dbo.fn_SplitWords(x.n.value('(text())[1]', 'nvarchar(500)')))) AS Word
        FROM @tokens.nodes('/w') x(n)
        """;

    // Условия панели сгенерированы ClayTree. До получения путей отбираем не более 100 совпадений.
    internal static string SELECT_ResourceMatches(string? treePredicate) => ResourceArea + $"""
        DECLARE @tokens xml = CONVERT(xml, @Words);
        DECLARE @terms TABLE (Word nvarchar(500) NOT NULL);
        INSERT INTO @terms SELECT x.n.value('(text())[1]', 'nvarchar(500)') FROM @tokens.nodes('/w') x(n);
        DECLARE @found TABLE (Code int PRIMARY KEY, Total int);
        INSERT INTO @found
        SELECT TOP (@Limit) r.КодРесурса, COUNT(*) OVER()
        FROM dbo.Ресурсы r
        CROSS APPLY (SELECT r.КодРесурса AS Id, r.РесурсРус AS Name, r.РесурсЛат AS LatinName, @QuickText AS QuickText) AS treeFields
        WHERE (@Currency=0 OR EXISTS (SELECT 1 FROM dbo.Валюты v WHERE v.КодВалюты=r.КодРесурса))
          AND (@Unused=0 OR NOT EXISTS(SELECT 1 FROM dbo.РесурсыЛица l WHERE l.КодРесурса=r.КодРесурса))
          AND (@IdCount=0 OR r.КодРесурса IN @Ids)
          AND {ResourceScopePredicate} AND {ResourcePersonPredicate} AND ({treePredicate ?? "1=1"})
          AND (@Restore IS NULL OR r.КодРесурса=@Restore)
          AND (r.КодРесурса=@Number OR NOT EXISTS (
              SELECT 1 FROM @terms t WHERE CHARINDEX(N' '+t.Word,N' '+r.РесурсRL)=0))
        ORDER BY r.L OPTION (RECOMPILE);
        ;WITH paths AS (
            SELECT r.КодРесурса, r.Parent, r.L, r.R
            FROM dbo.Ресурсы r INNER JOIN @found f ON f.Code=r.КодРесурса
            UNION ALL
            SELECT p.КодРесурса, p.Parent, p.L, p.R
            FROM paths c JOIN dbo.Ресурсы p ON p.КодРесурса=c.Parent AND p.L<c.L AND p.R>c.R
        )
        SELECT {ResourceProjection}, {ResourceFields}, CAST(CASE WHEN f.Code IS NULL THEN 0 ELSE 1 END AS bit) AS TextMatch,
               ISNULL(f.Total,0) AS Total
        FROM (SELECT DISTINCT КодРесурса FROM paths) a JOIN dbo.Ресурсы r ON r.КодРесурса=a.КодРесурса
        LEFT JOIN @found f ON f.Code=r.КодРесурса
        WHERE {ResourceScopePredicate}
        ORDER BY r.L OPTION (MAXRECURSION 0)
        """;

    /// <summary>Видимый в DS_person код лица сотрудника для UserRedirector.</summary>
    public const string SELECT_КодЛицаПоКодуСотрудника = """
        SELECT p.КодЛица FROM Инвентаризация.dbo.Сотрудники s
        LEFT JOIN dbo.vwКодыЛиц p ON p.КодЛица=s.КодЛица
        WHERE s.КодСотрудника=@EmployeeId
        """;

    /// <summary>F05. Фильтр WorkPlace=-1 не ограничивает тип расположения.</summary>
    internal const string SELECT_PersonWorkplaceLocations = """
        SELECT TOP (@Take) КодРасположения, РасположениеPath1
        FROM dbo.vwРасположения
        WHERE РабочееМесто = 1 AND Закрыто = 0 AND (@Id IS NULL OR КодРасположения=@Id)
          AND (@Search='' OR РасположениеPath1 LIKE '%'+@Search+'%' OR Расположение LIKE '%'+@Search+'%')
        ORDER BY L, КодРасположения
        """;

    /// <summary>Открытые расположения для назначения из Users.</summary>
    public const string SELECT_EmployeeLocations = """
        SELECT TOP (@LimitPlusOne) КодРасположения, РасположениеPath1
        FROM dbo.vwРасположения WHERE Закрыто=0 AND
        (@Search='' OR РасположениеPath1 LIKE '%'+@Search+'%' OR Расположение LIKE '%'+@Search+'%')
        ORDER BY L
        """;

    // Один и тот же снимок для показа предупреждения и атомарной проверки при записи.
    private const string WorkplaceSnapshot = """
        DECLARE @state nvarchar(max)
        SELECT @state=CONVERT(nvarchar(max), (
          SELECT s.ФИО AS Employee, s.КодОбщегоСотрудника AS GroupId, g.ФИО AS GroupName,
            w.Изменено AS ChangedAt, w.Изменил AS ChangedBy, a.ФИО AS Editor,
            t.РабочееМесто AS PlaceType,
            CASE WHEN EXISTS(SELECT 1 FROM dbo.vwРасположенияОрганизованыРабочиеМеста
                WHERE КодРасположения=@Target) THEN 1 ELSE 0 END AS Organized,
            CASE WHEN EXISTS(SELECT 1 FROM dbo.vwРасположенияОрганизованыРабочиеМеста
                WHERE КодРасположения=@Source)
              AND NOT EXISTS(SELECT 1 FROM dbo.РабочиеМеста m WITH (HOLDLOCK)
                JOIN dbo.Сотрудники c WITH (HOLDLOCK) ON c.КодСотрудника=m.КодСотрудника
                WHERE m.КодРасположения=@Source AND c.КодСотрудника<>@EmployeeId
                AND c.Состояние=0 AND c.КодЛица IS NOT NULL) THEN 1 ELSE 0 END AS Protected,
            (SELECT m.КодРасположения AS Id FROM dbo.РабочиеМеста m WITH (HOLDLOCK)
              WHERE m.КодСотрудника=@EmployeeId ORDER BY m.КодРасположения FOR XML PATH('Place'),TYPE),
            (SELECT c.КодСотрудника AS Id,c.ФИО AS Name,c.КодЛица AS PersonId
              FROM dbo.РабочиеМеста m WITH (HOLDLOCK)
              JOIN dbo.Сотрудники c WITH (HOLDLOCK) ON c.КодСотрудника=m.КодСотрудника
              WHERE m.КодРасположения=@Target AND c.КодСотрудника<>@EmployeeId AND c.Состояние=0
              ORDER BY c.Сотрудник,c.КодСотрудника FOR XML PATH('Occupant'),TYPE)
          FROM dbo.Сотрудники s WITH (HOLDLOCK)
          LEFT JOIN dbo.Сотрудники g WITH (HOLDLOCK) ON g.КодСотрудника=s.КодОбщегоСотрудника
          LEFT JOIN dbo.РабочиеМеста w WITH (HOLDLOCK) ON w.КодСотрудника=s.КодСотрудника AND w.КодРасположения=@Source
          LEFT JOIN dbo.Сотрудники a ON a.КодСотрудника=w.Изменил
          LEFT JOIN dbo.vwРасположения t ON t.КодРасположения=@Target
          WHERE s.КодСотрудника=@EmployeeId AND (@Source IS NULL OR w.КодСотрудника IS NOT NULL)
            AND (@Target IS NULL OR t.Закрыто=0 OR @Source=@Target)
          FOR XML PATH('State'),TYPE))

        """;

    internal const string SELECT_WorkplaceState = WorkplaceSnapshot + "SELECT @state";

    /// <summary>Роли 31/43/32 в области компании и текущий SID для рабочего места.</summary>
    internal const string SELECT_WorkplaceAccess = """
        SELECT CASE WHEN EXISTS (
            SELECT 1 FROM dbo.Сотрудники target
            WHERE target.КодСотрудника=@EmployeeId
              AND (@FromPersons=0 OR (ISNULL(target.Состояние,-1)<>3
                  AND NOT (target.КодОбщегоСотрудника IS NULL AND ISNULL(target.Состояние,-1)=0 AND target.КодЛица IS NULL)))
              AND EXISTS (SELECT 1 FROM dbo.fn_ТекущиеРоли() r
                  WHERE r.КодРоли IN (31,43,32)
                    AND (r.КодЛица=0 OR r.КодЛица IN
                        (SELECT КодЛица FROM dbo.fn_КомпанииСотрудника(target.КодСотрудника))))
              AND EXISTS (SELECT 1 FROM dbo.Сотрудники actor
                  WHERE actor.КодСотрудника=@ActorId AND actor.SID=SUSER_SID() AND SUSER_SNAME()=@Login)
        ) THEN 1 ELSE 0 END AS Value
        """;

    internal const string UPDATE_WorkplaceState = """
        SET XACT_ABORT ON
        BEGIN TRY
        BEGIN TRANSACTION

        """ + WorkplaceSnapshot + """
        IF @state IS NULL OR @state=N'' OR CONVERT(varbinary(max),@state)<>CONVERT(varbinary(max),@Expected)
          OR (@FromPersons=1 AND NOT EXISTS (SELECT 1 FROM dbo.Сотрудники s WITH (HOLDLOCK)
              WHERE s.КодСотрудника=@EmployeeId AND ISNULL(s.Состояние,-1)<>3
                AND NOT (s.КодОбщегоСотрудника IS NULL AND ISNULL(s.Состояние,-1)=0 AND s.КодЛица IS NULL)))
          OR NOT EXISTS(SELECT 1 FROM dbo.Сотрудники WHERE КодСотрудника=@ActorId AND SID=SUSER_SID() AND SUSER_SNAME()=@Login)
          OR NOT EXISTS(SELECT 1 FROM dbo.Сотрудники target WHERE target.КодСотрудника=@EmployeeId
              AND EXISTS(SELECT 1 FROM dbo.fn_ТекущиеРоли() r WHERE r.КодРоли IN (31,43,32)
                AND (r.КодЛица=0 OR r.КодЛица IN
                    (SELECT КодЛица FROM dbo.fn_КомпанииСотрудника(target.КодСотрудника)))))
        BEGIN ROLLBACK TRANSACTION SELECT 0 RETURN END
        DECLARE @changed int
        IF @Source IS NULL
          INSERT dbo.РабочиеМеста(КодСотрудника,КодРасположения) VALUES(@EmployeeId,@Target)
        ELSE IF @Target IS NULL OR EXISTS(SELECT 1 FROM dbo.РабочиеМеста WHERE КодСотрудника=@EmployeeId AND КодРасположения=@Target)
          DELETE dbo.РабочиеМеста WHERE КодСотрудника=@EmployeeId AND КодРасположения=@Source
        ELSE
          UPDATE dbo.РабочиеМеста SET КодРасположения=@Target WHERE КодСотрудника=@EmployeeId AND КодРасположения=@Source
        SET @changed=@@ROWCOUNT
        IF @changed=1 COMMIT TRANSACTION ELSE ROLLBACK TRANSACTION
        SELECT @changed
        END TRY
        BEGIN CATCH
          IF @@TRANCOUNT>0 ROLLBACK TRANSACTION
          DECLARE @error nvarchar(2048)
          SET @error=ERROR_MESSAGE()
          RAISERROR(N'%s',16,1,@error)
        END CATCH
        """;

    // F04. При редактировании владельца определяет сама запись замещения.
    internal const string SELECT_EmployeeReplacement = """
        SELECT ISNULL(r.КодЗамещенияСотрудников, 0) AS Id, s.КодСотрудника AS EmployeeId,
               s.Сотрудник AS EmployeeName, s.КодЛица AS PersonId,
               r.От AS StartDate, r.До AS ReturnDate, r.КодСотрудникаЗамещающего AS DeputyId,
               r.КодДокумента AS DocumentId, r.Примечания AS Notes, r.Изменено AS ChangedAt,
               r.Изменил AS ChangedBy, editor.Сотрудник AS Editor
        FROM dbo.Сотрудники s
        LEFT JOIN dbo.ЗамещенияСотрудников r ON r.КодСотрудникаЗамещаемого=s.КодСотрудника
            AND r.КодЗамещенияСотрудников=@Id
        LEFT JOIN dbo.Сотрудники editor ON editor.КодСотрудника=r.Изменил
        WHERE ((@Id=0 AND s.КодСотрудника=@EmployeeId)
           OR (@Id>0 AND r.КодЗамещенияСотрудников=@Id AND (@EmployeeId IS NULL OR @EmployeeId=s.КодСотрудника)))
          AND EXISTS (SELECT 1 FROM dbo.Сотрудники actor
                      WHERE (@ActorId IS NULL OR actor.КодСотрудника=@ActorId)
                        AND actor.SID=SUSER_SID()
                        AND (@Login IS NULL OR SUSER_SNAME()=@Login)
                        AND EXISTS (SELECT 1 FROM dbo.Сотрудники target
                                    WHERE target.КодСотрудника=s.КодСотрудника
                                      AND (target.КодСотрудника=actor.КодСотрудника
                                           OR EXISTS (SELECT 1 FROM dbo.fn_Подчинённые() p
                                                      WHERE p.КодСотрудника=target.КодСотрудника
                                                         OR p.КодСотрудника=target.КодНепосредственногоРуководителя))))
        """;

    private const string EmployeeReplacementAccessGuard = """
        EXISTS (SELECT 1 FROM dbo.Сотрудники actor
                WHERE (@ActorId IS NULL OR actor.КодСотрудника=@ActorId)
                  AND actor.SID=SUSER_SID()
                  AND (@Login IS NULL OR SUSER_SNAME()=@Login)
                  AND EXISTS (SELECT 1 FROM dbo.Сотрудники target
                              WHERE target.КодСотрудника=@EmployeeId
                                AND (target.КодСотрудника=actor.КодСотрудника
                                     OR EXISTS (SELECT 1 FROM dbo.fn_Подчинённые() p
                                                WHERE p.КодСотрудника=target.КодСотрудника
                                                   OR p.КодСотрудника=target.КодНепосредственногоРуководителя))))
        """;

    /// <summary>Право на историю замещений целевого сотрудника для SQL principal, ActorId и Login.</summary>
    internal const string SELECT_EmployeeReplacementAccess =
        "SELECT CASE WHEN " + EmployeeReplacementAccessGuard + " THEN 1 ELSE 0 END AS CanAccess";

    /// <summary>Оба направления замещений сотрудника без изменения исторических строк, только при праве по SQL principal.</summary>
    internal const string SELECT_EmployeeReplacementHistory = """
        SELECT r.КодЗамещенияСотрудников AS Id, r.КодСотрудникаЗамещаемого AS EmployeeId,
               replaced.Сотрудник AS EmployeeName, r.КодСотрудникаЗамещающего AS DeputyId,
               deputy.Сотрудник AS DeputyName, r.От AS StartDate, r.До AS ReturnDate,
               r.Примечания AS Notes, r.Изменено AS ChangedAt
        FROM dbo.ЗамещенияСотрудников r
        INNER JOIN dbo.Сотрудники replaced ON replaced.КодСотрудника=r.КодСотрудникаЗамещаемого
        INNER JOIN dbo.Сотрудники deputy ON deputy.КодСотрудника=r.КодСотрудникаЗамещающего
        WHERE (
        """ + EmployeeReplacementAccessGuard + """
        )
          AND (r.КодСотрудникаЗамещаемого=@EmployeeId OR r.КодСотрудникаЗамещающего=@EmployeeId)
        ORDER BY r.От,r.КодЗамещенияСотрудников
        """;

    /// <summary>Работающие сотрудники для выбора исполняющего обязанности.</summary>
    public const string SELECT_ActiveDeputies = """
        SELECT TOP (@LimitPlusOne) КодСотрудника, Сотрудник, Employee, Состояние
        FROM dbo.Сотрудники
        WHERE Состояние=0 AND (@Search='' OR Сотрудник LIKE '%'+@Search+'%' OR Employee LIKE '%'+@Search+'%')
        ORDER BY Сотрудник, КодСотрудника
        """;

    internal const string SELECT_ReplacementDocument = """
        SELECT 1 FROM dbo.vwДокументы d WHERE d.КодДокумента=@DocumentId
          AND (@PersonId IS NULL OR EXISTS (SELECT 1 FROM dbo.vwЛицаДокументов p
                WHERE p.КодДокумента=d.КодДокумента AND p.КодЛица=@PersonId))
        """;

    // Подчинённость, сроки и пересечения дополнительно проверяет штатный триггер.
    private const string ReplacementGuard = """
        IF NOT EXISTS (SELECT 1 FROM dbo.Сотрудники WHERE SID=SUSER_SID()
           AND КодСотрудника=@ActorId AND SUSER_SNAME()=@Login)
        BEGIN RAISERROR(N'Не удалось подтвердить сотрудника.',16,1) RETURN END
        IF NOT EXISTS (SELECT 1 FROM dbo.Сотрудники s INNER JOIN dbo.fn_Подчинённые() p
          ON p.КодСотрудника IN (s.КодСотрудника,s.КодНепосредственногоРуководителя)
          WHERE s.КодСотрудника=@EmployeeId AND ISNULL(s.КодЛица,0)=ISNULL(@PersonId,0))
        BEGIN RAISERROR(N'Замещаемый сотрудник Вам не подчинён.',16,1) RETURN END

        """;
    private const string DeputyGuard = """
        IF NOT EXISTS (SELECT 1 FROM dbo.Сотрудники WHERE КодСотрудника=@DeputyId AND Состояние=0)
        BEGIN RAISERROR(N'Исполняющий обязанности не работает.',16,1) RETURN END

        """;
    private const string ReplacementKey = """
        WHERE КодЗамещенияСотрудников=@Id AND КодСотрудникаЗамещаемого=@EmployeeId AND Изменено=@ChangedAt
        SELECT @@ROWCOUNT
        """;
    // INSTEAD OF INSERT создаёт строку внутри триггера. Сначала исключаем уже существующую
    // пару на этот период, затем читаем единственный ключ под той же блокировкой.
    internal const string INSERT_EmployeeReplacement = ReplacementGuard + DeputyGuard + """
        SET XACT_ABORT ON
        DECLARE @NewId int
        BEGIN TRY
            BEGIN TRANSACTION
            IF EXISTS (SELECT 1 FROM dbo.ЗамещенияСотрудников WITH (UPDLOCK,HOLDLOCK)
                WHERE КодСотрудникаЗамещаемого=@EmployeeId AND КодСотрудникаЗамещающего=@DeputyId
                  AND От=@StartDate AND До=@ReturnDate)
            BEGIN
                ROLLBACK TRANSACTION
                SELECT 0
                RETURN
            END
            INSERT dbo.ЗамещенияСотрудников
                (От,До,КодСотрудникаЗамещаемого,КодСотрудникаЗамещающего,КодДокумента,Примечания)
            VALUES (@StartDate,@ReturnDate,@EmployeeId,@DeputyId,@DocumentId,@Notes)
            SELECT @NewId=CASE WHEN COUNT(*)=1 THEN MIN(КодЗамещенияСотрудников) END
            FROM dbo.ЗамещенияСотрудников
            WHERE КодСотрудникаЗамещаемого=@EmployeeId AND КодСотрудникаЗамещающего=@DeputyId
              AND От=@StartDate AND До=@ReturnDate AND КодДокумента=@DocumentId
            IF ISNULL(@NewId,0)>0 COMMIT TRANSACTION ELSE ROLLBACK TRANSACTION
            SELECT ISNULL(@NewId,0)
        END TRY
        BEGIN CATCH
            IF XACT_STATE()<>0 ROLLBACK TRANSACTION
            DECLARE @Failure nvarchar(2048)
            SET @Failure=ERROR_MESSAGE()
            RAISERROR(N'%s',16,1,@Failure)
        END CATCH
        """;
    internal const string UPDATE_EmployeeReplacement = ReplacementGuard + DeputyGuard + """
        UPDATE dbo.ЗамещенияСотрудников SET От=@StartDate, До=@ReturnDate,
            КодСотрудникаЗамещающего=@DeputyId, КодДокумента=@DocumentId, Примечания=@Notes

        """ + ReplacementKey;
    internal const string DELETE_EmployeeReplacement = ReplacementGuard + "DELETE FROM dbo.ЗамещенияСотрудников " + ReplacementKey;

    // F07. Полномочия окна V4 и отдельные ограничения действующих процедур записи.
    internal const string SELECT_EmployeePhotoAccess = """
        SELECT s.КодСотрудника AS Id, s.Сотрудник AS Name,
               CASE WHEN EXISTS (SELECT 1 FROM dbo.fn_ТекущиеРоли() r WHERE r.КодРоли IN (31,32,43)
                   AND (r.КодЛица=0 OR r.КодЛица IN (SELECT КодЛица FROM dbo.fn_КомпанииСотрудника(s.КодСотрудника))))
                   THEN 1 ELSE 0 END AS CanAdd,
               CASE WHEN s.КодЛица IS NULL AND s.Состояние=0 THEN 1 ELSE 0 END AS IsGroup,
               permissions.OriginalAllowed, permissions.MiniAllowed,
               t.Изменено AS MiniChangedAt, t.Изменил AS MiniChangedBy, editor.ФИО AS MiniEditor
        FROM dbo.Сотрудники s
        LEFT JOIN dbo.ThumbnailPhotos t ON t.КодСотрудника=s.КодСотрудника
        LEFT JOIN dbo.Сотрудники editor ON editor.КодСотрудника=t.Изменил
        OUTER APPLY (
            SELECT MAX(CASE WHEN r.КодРоли IN (31,32) THEN 1 ELSE 0 END) AS OriginalAllowed,
                   MAX(CASE WHEN r.КодРоли IN (31,32,43) THEN 1 ELSE 0 END) AS MiniAllowed
            FROM dbo.fn_ТекущиеРоли() r
            WHERE r.КодЛица IN (0,s.КодЛицаЗаказчика) OR r.КодЛица IN
                (SELECT КодЛица FROM dbo.Должности WHERE КодСотрудника=s.КодСотрудника)
        ) permissions
        WHERE s.КодСотрудника=@Id
        """;

    internal const string SELECT_EmployeePhotoList = """
        SELECT p.КодФотографииСотрудника AS Id, p.ДатаФотографирования AS Taken,
               p.Изменено AS ChangedAt, p.Изменил AS ChangedBy, e.Сотрудник AS Editor
        FROM dbo.ФотографииСотрудников p LEFT JOIN dbo.Сотрудники e ON e.КодСотрудника=p.Изменил
        WHERE p.КодСотрудника=@Id ORDER BY p.КодФотографииСотрудника DESC
        """;

    internal const string SELECT_EmployeesWithPhotos = """
        SELECT s.КодСотрудника AS Id, s.Сотрудник AS Name, s.КодЛицаЗаказчика AS CompanyId,
               l.Кличка AS Company, t.Изменено AS MiniChangedAt, t.Изменил AS MiniChangedBy,
               editor.Сотрудник AS MiniEditor
        FROM dbo.Сотрудники s
        LEFT JOIN dbo.ThumbnailPhotos t ON t.КодСотрудника=s.КодСотрудника
        LEFT JOIN dbo.Сотрудники editor ON editor.КодСотрудника=t.Изменил
        LEFT JOIN dbo.ЛицаЗаказчики l ON l.КодЛица=s.КодЛицаЗаказчика
        WHERE s.Состояние<3 AND EXISTS(
            SELECT 1 FROM dbo.ФотографииСотрудников p WHERE p.КодСотрудника=s.КодСотрудника)
        ORDER BY s.Сотрудник, s.КодСотрудника
        """;

    internal const string SP_EmployeePhotoInsert = "dbo.sp_ФотографииСотрудников_Ins";
    internal const string SP_EmployeeThumbnailUpsert = "dbo.sp_ThumbnailPhotos_InsUpd";

    // C01. По коду сотрудника выбирается последний оригинал, по коду фото — только его владелец.
    internal const string SELECT_EmployeePhoto = """
        DECLARE @Owner int
        SET @Owner = @EmployeeId
        IF @Owner IS NULL
            SELECT @Owner=КодСотрудника FROM dbo.ФотографииСотрудников WHERE КодФотографииСотрудника=@PhotoId
        SELECT s.КодСотрудника AS EmployeeId,
               CASE WHEN s.КодЛица IS NULL AND s.Состояние=0 THEN 1 ELSE 0 END AS IsGroup,
               CASE WHEN @Mini=1 THEN t.Изменено ELSE f.Изменено END AS Modified,
               CASE WHEN @Mini=1 THEN CONVERT(varbinary(max),t.Фотография)
                    ELSE CONVERT(varbinary(max),f.Фотография) END AS Bytes
        FROM dbo.Сотрудники s
        OUTER APPLY (SELECT TOP 1 p.Фотография,p.Изменено,p.КодФотографииСотрудника
                     FROM dbo.ФотографииСотрудников p WHERE p.КодСотрудника=s.КодСотрудника
                     AND (@PhotoId IS NULL OR p.КодФотографииСотрудника=@PhotoId)
                     ORDER BY p.КодФотографииСотрудника DESC) f
        LEFT JOIN dbo.ThumbnailPhotos t ON t.КодСотрудника=s.КодСотрудника AND @Mini=1
        WHERE s.КодСотрудника=@Owner
          AND (@PhotoId IS NULL OR f.КодФотографииСотрудника=@PhotoId)
        """;

    // F03. Основная запись и оператор последнего изменения.
    internal const string SELECT_UserFields = """
        SELECT s.КодСотрудника AS Id, s.КодЛица AS PersonId, s.Фамилия AS Surname,
               s.Имя AS Given, s.Отчество AS Patronymic, s.LastName, s.FirstName, s.MiddleName,
               s.КодЛицаЗаказчика AS OrganizationId, s.Состояние AS Status, s.Login, s.AccountDisabled,
               s.DisplayName, s.ЛичнаяПапка AS Folder, s.Язык AS Language, s.Примечания AS Notes,
               s.GUID, s.Email, s.AccountExpires, s.Изменено AS ChangedAt, s.Изменил AS ChangedById,
               editor.Сотрудник AS ChangedBy, customer.Кличка AS OrganizationName
        FROM dbo.Сотрудники s LEFT JOIN dbo.Сотрудники editor ON editor.КодСотрудника=s.Изменил
        LEFT JOIN dbo.ЛицаЗаказчики customer ON customer.КодЛица=s.КодЛицаЗаказчика
        WHERE s.КодСотрудника=@Id
        """;

    // DS_doc находится на сервере справочников. Идентификатор лица получаем на DS_user.
    internal const string SELECT_UserPassport = """
        SELECT p.КодТерритории AS CountryId, p.ДатаРождения AS BirthDate, p.ИНН AS TaxId,
            CASE WHEN EXISTS (SELECT 1 FROM Справочники.dbo.ФорматНомеровРегистрацииЛиц f
                WHERE f.КодТерритории=p.КодТерритории) THEN 1 ELSE 0 END AS ShowTax,
            x.КодЛица AS CardId, x.ФамилияРус AS Surname, x.ИмяРус AS Given, x.ОтчествоРус AS Patronymic,
            x.ФамилияЛат AS LastName, x.ИмяЛат AS FirstName, x.ОтчествоЛат AS MiddleName
        FROM Справочники.dbo.vwЛица p
        OUTER APPLY (SELECT TOP 1 * FROM Справочники.dbo.vwКарточкиФизЛиц c
          WHERE c.КодЛица=p.КодЛица AND CONVERT(date,GETDATE()) >= c.От
            AND CONVERT(date,GETDATE()) < c.До ORDER BY c.От DESC) x
        WHERE p.КодЛица=@PersonId
        """;
    internal const string SELECT_UserCountry = """
        SELECT CASE WHEN @Language <> 'ru' AND Caption <> '' THEN Caption ELSE Территория END
        FROM dbo.Территории WHERE КодТерритории=@Id
        """;
    internal const string SELECT_UserTranslit = "SELECT dbo.fn_TransLit(@word)";
    internal const string SELECT_UserOu = "SELECT [Path] FROM dbo.vwADSI_AllUsers WHERE Login=@Login";
    internal const string SELECT_UserAccountFeatures = """
        SELECT OBJECT_ID(N'master.dbo.sp_UserGetStatus') AS StatusProc,
            COALESCE(OBJECT_ID(N'dbo.sp_UserUnlock'),OBJECT_ID(N'master.dbo.sp_UserUnlock')) AS UnlockProc,
            OBJECT_ID(N'dbo.vwADSI_AllUsers') AS DirectoryView
        """;
    internal const string SP_UserGetStatus = "master.dbo.sp_UserGetStatus";
    internal const string SP_UserUnlock = "sp_UserUnlock";

    // Имена колонок берутся только из фиксированного списка EmployeeFields.
    internal const string UPDATE_UserFields = """
        UPDATE dbo.Сотрудники SET {0}
        WHERE КодСотрудника=@Id AND {1}
        SELECT @@ROWCOUNT
        """;

    /// <summary>Подтверждённая процедура синхронизации списков Safe/Blocked.</summary>
    internal const string SP_SlBlSynchronize = "dbo.sp_MailboxesSlBlSynchronize";

    /// <summary>Проверяет существование процедуры, EXECUTE и три совместимых параметра.</summary>
    internal const string SELECT_SlBlProcedureAvailable = """
        SELECT CONVERT(bit,CASE WHEN OBJECT_ID(@Name,'P') IS NOT NULL
          AND HAS_PERMS_BY_NAME(@Name,'OBJECT','EXECUTE')=1
          AND (SELECT COUNT(*) FROM sys.parameters WHERE object_id=OBJECT_ID(@Name))=3
          AND (SELECT COUNT(*) FROM sys.parameters WHERE object_id=OBJECT_ID(@Name) AND is_output=0 AND
               ((name IN ('@AddressSet','@SlBl') AND TYPE_NAME(system_type_id) IN ('varchar','nvarchar')
                 AND (max_length=-1 OR max_length >=
                      (CASE name WHEN '@AddressSet' THEN @AddressLength ELSE @ListLength END) *
                      (CASE TYPE_NAME(system_type_id) WHEN 'nvarchar' THEN 2 ELSE 1 END)))
                OR (name='@BlockSet' AND TYPE_NAME(system_type_id) IN ('bit','tinyint','int'))))=3
          THEN 1 ELSE 0 END)
        """;

    /// <summary>ФИО сотрудников для страницы отчёта по уникальным кодам авторов.</summary>
    internal const string SELECT_ModificationAuthors = "SELECT КодСотрудника AS Id, ФИО AS Name FROM dbo.Сотрудники WHERE КодСотрудника IN @Ids";

    #region NumPool

    internal const string SELECT_NumPoolAccess = """
        SELECT CONVERT(bit,ISNULL(HAS_PERMS_BY_NAME(N'dbo.vwНомераТфОП','OBJECT','SELECT'),0)) AS CanRead,
               CONVERT(bit,ISNULL(HAS_PERMS_BY_NAME(N'dbo.vwНомераТфОП','OBJECT','INSERT'),0)) AS CanInsert,
               CONVERT(bit,ISNULL(HAS_PERMS_BY_NAME(N'dbo.vwНомераТфОП','OBJECT','UPDATE'),0)) AS CanUpdate,
               CONVERT(bit,ISNULL(HAS_PERMS_BY_NAME(N'dbo.vwНомераТфОП','OBJECT','DELETE'),0)) AS CanDelete;
        """;

    internal const string SELECT_NumPoolHeader = """
        SELECT n.НомерТфОП AS Number,n.КодНомернойЁмкости AS CapacityId,n.ВходящийДля AS IncomingFor,
          n.ВходящийНаНомер AS IncomingTo,n.Примечания AS Notes,CONVERT(decimal(5,0),n.Контроль) AS [Control],
          n.Изменил AS ChangedBy,s.ФИО AS ChangedByName,n.Изменено AS ChangedAt
        FROM dbo.vwНомераТфОП n {0}
        LEFT JOIN dbo.Сотрудники s ON s.КодСотрудника=n.Изменил WHERE n.НомерТфОП=@Id;
        """;

    internal const string SELECT_NumPoolConnections = """
        SELECT p.КодПодключенияТелефонии AS Id,c.ПодключениеТелефонии+' '+ISNULL(c.Интерфейс,'') AS Name,CONVERT(tinyint,0) AS Private,
          p.Изменил AS ChangedBy,ISNULL(s.ФИО,'#'+CONVERT(varchar,p.Изменил)) AS ChangedByName,p.Изменено AS ChangedAt
        FROM dbo.vwПодключенияТелефонииНомераТфОП p
        JOIN dbo.vwПодключенияТелефонии c ON c.КодПодключенияТелефонии=p.КодПодключенияТелефонии
        LEFT JOIN dbo.Сотрудники s ON s.КодСотрудника=p.Изменил WHERE p.НомерТфОП=@Id ORDER BY Name,Id;
        """;

    internal const string SELECT_NumPoolEmployees = """
        SELECT p.КодСотрудника AS Id,e.Сотрудник AS Name,p.Private,
          p.Изменил AS ChangedBy,ISNULL(s.ФИО,'#'+CONVERT(varchar,p.Изменил)) AS ChangedByName,p.Изменено AS ChangedAt
        FROM dbo.vwНомераТфОП_Сотрудники p JOIN dbo.Сотрудники e ON e.КодСотрудника=p.КодСотрудника
        LEFT JOIN dbo.Сотрудники s ON s.КодСотрудника=p.Изменил WHERE p.НомерТфОП=@Id ORDER BY Name,Id;
        """;

    internal const string SELECT_NumPoolCustomers = """
        SELECT p.КодЛица AS Id,c.Кличка AS Name,CONVERT(tinyint,0) AS Private,
          p.Изменил AS ChangedBy,ISNULL(s.ФИО,'#'+CONVERT(varchar,p.Изменил)) AS ChangedByName,p.Изменено AS ChangedAt
        FROM dbo.vwНомераТфОП_Лица p JOIN dbo.ЛицаЗаказчики c ON c.КодЛица=p.КодЛица
        LEFT JOIN dbo.Сотрудники s ON s.КодСотрудника=p.Изменил WHERE p.НомерТфОП=@Id ORDER BY Name,Id;
        """;

    internal const string NumPoolPhoneSubscriber = "ISNULL(ts.ФИО+ISNULL(' ('+NULLIF(t.Подключено,'')+')',''),t.Подключено)";

    internal const string SELECT_NumPoolPhones = """
        SELECT p.КодТелефонногоНомера AS Id,ISNULL(t.ПолныйНомер+' '+
        """ + NumPoolPhoneSubscriber + """
        ,'#'+CONVERT(varchar,p.КодТелефонногоНомера)) AS Name,CONVERT(tinyint,0) AS Private,
          p.Изменил AS ChangedBy,ISNULL(s.ФИО,'#'+CONVERT(varchar,p.Изменил)) AS ChangedByName,p.Изменено AS ChangedAt
        FROM dbo.vwНомераТфОП_Телефоны p LEFT JOIN dbo.vwТелефонныеНомераИзменение t ON t.КодТелефонногоНомера=p.КодТелефонногоНомера
        LEFT JOIN dbo.Сотрудники ts ON ts.КодСотрудника=t.КодСотрудника
        LEFT JOIN dbo.Сотрудники s ON s.КодСотрудника=p.Изменил WHERE p.НомерТфОП=@Id ORDER BY Name,Id;
        """;

    internal const string INSERT_NumPoolHeader = """
        INSERT dbo.vwНомераТфОП (НомерТфОП,КодНомернойЁмкости,ВходящийДля,ВходящийНаНомер,Примечания,Контроль)
        VALUES (@Id,@CapacityId,@IncomingFor,@IncomingTo,@Notes,@Control);
        """;
    internal const string UPDATE_NumPoolHeader = """
        UPDATE dbo.vwНомераТфОП SET ВходящийДля=@IncomingFor,ВходящийНаНомер=@IncomingTo,Примечания=@Notes,Контроль=@Control
        WHERE НомерТфОП=@Id;
        """;
    internal const string DELETE_NumPoolHeader = "DELETE dbo.vwНомераТфОП WHERE НомерТфОП=@Id;";
    internal const string INSERT_NumPoolLinks = "INSERT dbo.{0} (НомерТфОП,{1}{2}) VALUES {3};";
    internal const string DELETE_NumPoolLinks = "DELETE dbo.{0} WHERE НомерТфОП=@Id AND {1} IN @Keys;";
    internal const string DELETE_NumPoolAllLinks = "DELETE dbo.{0} WHERE НомерТфОП=@Id;";

    internal const string NumPoolCapacitySource = "SELECT КодНомернойЁмкости AS Id,НомернаяЁмкость AS Name FROM dbo.vwНомерныеЁмкостиСписок";
    internal const string NumPoolConnectionSource = "SELECT КодПодключенияТелефонии AS Id,ПодключениеТелефонии+' '+ISNULL(Интерфейс,'') AS Name FROM dbo.vwПодключенияТелефонии";
    internal const string NumPoolCustomerSource = "SELECT КодЛица AS Id,Кличка AS Name FROM dbo.ЛицаЗаказчики";
    internal const string NumPoolEmployeeSource = "SELECT КодСотрудника AS Id,Сотрудник AS Name FROM dbo.Сотрудники WHERE Состояние=0";
    internal const string NumPoolPhoneSource = """
        SELECT t.КодТелефонногоНомера AS Id,ISNULL(t.ПолныйНомер+ISNULL('['+NULLIF(t.ТелефонныйНомер,t.ПолныйНомер)+']','')+' '+
        """ + NumPoolPhoneSubscriber + """
        ,'#'+CONVERT(varchar,t.КодТелефонногоНомера)) AS Name
        FROM dbo.vwТелефонныеНомераИзменение t LEFT JOIN dbo.Сотрудники ts ON ts.КодСотрудника=t.КодСотрудника
        """;
    internal const string SELECT_NumPoolOptions = "SELECT TOP (@Limit) Id,Name FROM ({0}) x WHERE (@Id IS NULL OR Id=@Id) AND Name LIKE @Pattern ORDER BY Name,Id;";
    internal const string SELECT_NumPoolLinkKeys = "SELECT Id FROM ({0}) x WHERE Id IN @Keys;";

    #endregion

    /// <summary>Пригодное рабочее место и признак склада для инвентаризации.</summary>
    public const string SELECT_LocationFactSite = """
        SELECT КодРасположения AS Id, РасположениеPath1 AS Name, CONVERT(bit,CASE WHEN РабочееМесто=4 THEN 1 ELSE 0 END) AS IsWarehouse
        FROM dbo.vwРасположения {0}
        WHERE КодРасположения=@LocationId AND РабочееМесто IN (1,2,3,4,5) AND Закрыто=0;
        """;

    /// <summary>Инвентаризация рабочего места: учётное местоположение и последний факт.</summary>
    public const string SELECT_LocationFactRows = """
        WITH Booked AS (
            SELECT e.КодОборудования AS Id, r.От AS FromUtc,
                   t.ТипОборудования + ISNULL(' '+NULLIF(e.СетевоеИмя,''),'')
                   + ISNULL(' '+NULLIF(m.МодельОборудования,''),'') + ISNULL(' PN:'+NULLIF(m.PN,''),'')
                   + ISNULL(' SN:'+NULLIF(e.SN,''),'') + ISNULL(' '+NULLIF(sim.НомерТелефона,''),'')
                   + ISNULL(' ('+NULLIF(e.Примечания,'')+')','') AS Name
            FROM dbo.ОборудованиеРасположение r
            JOIN dbo.vwОборудование e ON e.КодОборудования=r.КодОборудования AND e.Списано IS NULL
            JOIN dbo.МоделиОборудования m ON m.КодМоделиОборудования=e.КодМоделиОборудования
            JOIN dbo.ТипыОборудования t ON t.КодТипаОборудования=m.КодТипаОборудования
            OUTER APPLY (SELECT TOP (1) s.НомерТелефона FROM dbo.vwSIMКарты s
                         WHERE s.КодОборудования=e.КодОборудования ORDER BY s.НомерТелефона) sim
            WHERE r.КодРасположения=@LocationId AND (@ItOnly=0 OR m.КодТипаОборудования<100)
              AND NOT EXISTS (SELECT 1 FROM dbo.ОборудованиеРасположение x WHERE x.КодОборудования=r.КодОборудования AND x.От>r.От)
        ), Observed AS (
            SELECT a.КодОборудования AS Id, a.Оборудование AS Name, a.ВремяПроверки AS CheckedAt,
                   a.КодРасположения AS LocationId, l.РасположениеPath1 AS LocationName,
                   CONVERT(bit,a.СломаноРемонтуНеПодлежит) AS Broken, a.Примечание AS Notes
            FROM dbo.vwРеальноеРасположениеОборудования a
            JOIN dbo.vwРасположения l ON l.КодРасположения=a.КодРасположения
            JOIN dbo.vwОборудование e ON e.КодОборудования=a.КодОборудования AND e.Списано IS NULL
            JOIN dbo.МоделиОборудования m ON m.КодМоделиОборудования=e.КодМоделиОборудования
            WHERE a.КодРасположения=@LocationId AND (@ItOnly=0 OR m.КодТипаОборудования<100)
              AND NOT EXISTS (SELECT 1 FROM dbo.vwРеальноеРасположениеОборудования x WHERE x.КодОборудования=a.КодОборудования AND x.ВремяПроверки>a.ВремяПроверки)
              AND NOT EXISTS (SELECT 1 FROM dbo.ОборудованиеРасположение r WHERE r.КодОборудования=a.КодОборудования AND r.От>a.ВремяПроверки)
        )
        SELECT COALESCE(b.Id,a.Id) AS Id, COALESCE(b.Name,a.Name) AS Name, a.CheckedAt, a.LocationId, a.LocationName,
               ISNULL(a.Broken,0) AS Broken, ISNULL(a.Notes,'') AS Notes
        FROM Booked b FULL JOIN Observed a ON a.Id=b.Id
        WHERE (@ResponsibleId IS NULL OR EXISTS (SELECT 1 FROM dbo.vwОборудованиеСписок x WHERE x.КодОборудования=b.Id AND x.КодСотрудника=@ResponsibleId))
        ORDER BY COALESCE(b.Name,a.Name), CASE WHEN b.FromUtc<a.CheckedAt THEN a.CheckedAt END, COALESCE(b.Id,a.Id);
        """;

    /// <summary>Поиск по штатной функции, с IT-фильтром для конкретной найденной строки.</summary>
    public const string SELECT_LocationFactEquipment = """
        SELECT TOP (@Limit) f.КодОборудования AS Id, f.Найдено AS MatchText, f.Оборудование AS Name,
               f.SN AS SerialNumber, f.Владелец AS OwnerName, f.ИнвентарныйНомер AS InventoryNumber
        FROM dbo.fn_ПоискОборудования(@Search) f
        JOIN dbo.vwОборудование e ON e.КодОборудования=f.КодОборудования AND e.Списано IS NULL
        JOIN dbo.МоделиОборудования m ON m.КодМоделиОборудования=e.КодМоделиОборудования
        WHERE (@ItOnly=0 OR m.КодТипаОборудования<100) AND (@EquipmentId IS NULL OR e.КодОборудования=@EquipmentId)
        ORDER BY f.КодОборудования;
        """;

    /// <summary>Контекст подтверждения. Подсказка блокировки используется только при записи.</summary>
    public const string SELECT_LocationFactContext = """
        SELECT e.КодОборудования AS EquipmentId, e.КодЛицаВладельца AS OwnerId, ISNULL(o.Кличка,'') AS OwnerName,
               ISNULL(NULLIF(e.СетевоеИмя,'')+' ','')+ISNULL(m.МодельОборудования,'')+ISNULL(' SN: '+NULLIF(e.SN,''),'') AS FactName,
               ISNULL(b.ИнвентарныйНомер,'') AS InventoryNumber, r.КодРасположения AS BookedLocationId,
               ISNULL(l.РасположениеPath1,'') AS BookedLocationName, r.От AS BookedFromUtc, e.Изменено AS EquipmentChangedAt
        FROM dbo.vwОборудование e {0}
        JOIN dbo.МоделиОборудования m ON m.КодМоделиОборудования=e.КодМоделиОборудования
        LEFT JOIN dbo.ЛицаЗаказчики o ON o.КодЛица=e.КодЛицаВладельца
        OUTER APPLY (SELECT TOP (1) r.КодРасположения,r.От FROM dbo.ОборудованиеРасположение r {0}
                     WHERE r.КодОборудования=e.КодОборудования ORDER BY r.От DESC) r
        LEFT JOIN dbo.vwРасположения l ON l.КодРасположения=r.КодРасположения
        OUTER APPLY (SELECT TOP (1) b.ИнвентарныйНомер FROM dbo.ОборудованиеБухУчета b
                     WHERE b.КодОборудования=e.КодОборудования AND b.До IS NULL ORDER BY b.От DESC,b.КодОборудованияБухУчета DESC) b
        WHERE e.КодОборудования=@EquipmentId AND e.Списано IS NULL;
        """;

    /// <summary>Штатная запись проверки и контроль результата через то же представление.</summary>
    public const string INSERT_LocationFact = """
        INSERT dbo.vwРеальноеРасположениеОборудования(ВремяПроверки,КодОборудования,Оборудование,КодРасположения,СломаноРемонтуНеПодлежит,Примечание)
        VALUES(@CheckedAt,@EquipmentId,@FactName,@LocationId,@Broken,@Notes);
        SELECT COUNT(*) FROM dbo.vwРеальноеРасположениеОборудования
        WHERE КодОборудования=@EquipmentId AND КодРасположения=@LocationId AND ВремяПроверки=@CheckedAt;
        """;

    /// <summary>Фактические права SQL и время для двух записей одной операции.</summary>
    public const string SELECT_LocationFactWriteAccess = """
        SELECT GETUTCDATE() AS NowUtc,
               CONVERT(bit,ISNULL(HAS_PERMS_BY_NAME(N'dbo.vwРеальноеРасположениеОборудования','OBJECT','INSERT'),0)) AS CanConfirm,
               CONVERT(bit,ISNULL(HAS_PERMS_BY_NAME(N'dbo.ОборудованиеРасположение','OBJECT','INSERT'),0)) AS CanMove;
        """;

    /// <summary>Определения доступных пользователю разделов отчёта.</summary>
    public const string SELECT_ModificationReports = """
        SELECT КодЗапроса AS Id, Запрос AS Name, [SQL] AS [Sql], Форма AS FormReference
        FROM dbo.ЗапросыИзмененияБД ORDER BY Запрос, КодЗапроса;
        """;

    /// <summary>Схема SQL-определения отчёта, включая пустой результат.</summary>
    public const string SELECT_ModificationReportSchema = "SELECT TOP (0) * FROM ({0}) AS p";

    /// <summary>Фильтрация отчёта по календарным датам хранения и автору.</summary>
    public const string SELECT_ModificationReportFiltered = """
        SELECT p.* FROM ({0}) AS p
        WHERE CONVERT(date, p.[Изменено]) BETWEEN @DateFrom AND @DateTo
          AND (@EmployeeId IS NULL OR p.[Изменил]=@EmployeeId)
        """;

    /// <summary>Количество строк и одна страница раздела отчёта.</summary>
    public const string SELECT_ModificationReportPage = """
        SELECT COUNT_BIG(*) FROM ({0}) AS p;
        SELECT * FROM (
            SELECT p.*, ROW_NUMBER() OVER (ORDER BY p.[Изменено] DESC, p.{1}, p.[Изменил]) AS __clay_report_row
            FROM ({0}) AS p
        ) AS ranked WHERE __clay_report_row BETWEEN @FirstRow AND @LastRow ORDER BY __clay_report_row;
        """;

    /// <summary>Снимок прав на действия с FMTN через штатное представление.</summary>
    public const string SELECT_SimFmtnAccess = """
        SELECT CONVERT(bit,ISNULL(HAS_PERMS_BY_NAME(N'dbo.vwSIMКартыFMTN','OBJECT','SELECT'),0)) AS CanRead,
               CONVERT(bit,ISNULL(HAS_PERMS_BY_NAME(N'dbo.vwSIMКартыFMTN','OBJECT','INSERT'),0)) AS CanInsert,
               CONVERT(bit,ISNULL(HAS_PERMS_BY_NAME(N'dbo.vwSIMКартыFMTN','OBJECT','UPDATE'),0)) AS CanUpdate,
               CONVERT(bit,ISNULL(HAS_PERMS_BY_NAME(N'dbo.vwSIMКартыFMTN','OBJECT','DELETE'),0)) AS CanDelete;
        """;

    /// <summary>FMTN по точному строковому ключу. Место для доверенной SQL-подсказки блокировки.</summary>
    public const string SELECT_SimFmtn = """
        SELECT f.ПрефиксFMTN AS Prefix,f.КороткийНомер AS ShortNumber,f.Описание AS Description,
               f.Изменил AS ChangedBy,e.Сотрудник AS ChangedByName,f.Изменено AS ChangedAt
        FROM dbo.vwSIMКартыFMTN f {0}
        LEFT JOIN dbo.Сотрудники e ON e.КодСотрудника=f.Изменил
        WHERE f.ПрефиксFMTN=@Key;
        """;

    /// <summary>Создание отдельной записи FMTN.</summary>
    public const string INSERT_SimFmtn = """
        INSERT dbo.vwSIMКартыFMTN (ПрефиксFMTN,КороткийНомер,Описание) VALUES (@Prefix,@ShortNumber,@Description);
        """;

    /// <summary>Изменение FMTN по исходному ключу, в том числе замена строкового префикса.</summary>
    public const string UPDATE_SimFmtn = """
        UPDATE dbo.vwSIMКартыFMTN SET ПрефиксFMTN=@Prefix,КороткийНомер=@ShortNumber,Описание=@Description
        WHERE ПрефиксFMTN=@Key;
        """;

    /// <summary>Удаление FMTN по строковому ключу.</summary>
    public const string DELETE_SimFmtn = "DELETE dbo.vwSIMКартыFMTN WHERE ПрефиксFMTN=@Key;";

    /// <summary>Поиск разрешённых почтовых адресов в штатном представлении.</summary>
    public const string SELECT_SlBlAddresses = """
        SELECT DISTINCT TOP (@Limit) Address FROM dbo.vwMailBoxesAddresses
        WHERE Address LIKE @Pattern ORDER BY Address;
        """;

    /// <summary>Восстановление точного почтового адреса.</summary>
    public const string SELECT_SlBlAddressById = "SELECT Address FROM dbo.vwMailBoxesAddresses WHERE Address=@Address;";

    /// <summary>Безопасный и заблокированный списки одного почтового адреса.</summary>
    public const string SELECT_SlBlLists = """
        SELECT MAX(CASE WHEN Block=0 THEN SlBl END) AS SafeList,
               MAX(CASE WHEN Block=1 THEN SlBl END) AS BlockedList
        FROM dbo.vwMailBoxesAddressesSlBl WHERE Address=@Address GROUP BY Address;
        """;

    /// <summary>Сверка фактического и желаемого содержимого через штатный parser. Выполняется только чтение.</summary>
    public const string SELECT_SlBlDifferences = """
        DECLARE @Actual nvarchar(max);
        SET @Actual = ISNULL((SELECT SlBl FROM dbo.vwMailBoxesAddressesSlBl WHERE Address=@Address AND Block=@Block),N'');
        WITH SavedWords AS (SELECT DISTINCT word FROM dbo.fn_SplitText(@Actual)),
             DraftWords AS (SELECT DISTINCT word FROM dbo.fn_SplitText(@Text)),
             NotDeleted AS (SELECT word FROM SavedWords EXCEPT SELECT word FROM DraftWords),
             NotSaved AS (SELECT word FROM DraftWords EXCEPT SELECT word FROM SavedWords)
        SELECT ISNULL(STUFF((SELECT N', '+word FROM NotDeleted ORDER BY word FOR XML PATH(''),TYPE).value('.', 'nvarchar(max)'),1,2,N''),N'') AS NotDeleted,
               ISNULL(STUFF((SELECT N', '+word FROM NotSaved ORDER BY word FOR XML PATH(''),TYPE).value('.', 'nvarchar(max)'),1,2,N''),N'') AS NotSaved;
        """;

    /// <summary>
    /// Выборка всех медицинских исследований с названием типа.
    /// Возвращает базовый запрос без WHERE и ORDER BY —
    /// фильтрация и сортировка добавляются динамически через <see cref="Clayzor.Lib.Web.Controls.ClayDataQuery"/>.
    /// </summary>
    public const string SELECT_МедицинскиеАнализы = @"
-- Основные поля исследования
SELECT a.КодМедицинскогоАнализа,       -- идентификатор исследования
       a.КодТипаМедицинскогоАнализа,   -- код типа исследования
       a.НазваниеАнализа,             -- наименование
       a.НормаОтЖенщины,              -- нижняя граница нормы (женщины)
       a.НормаПоЖенщины,              -- верхняя граница нормы (женщины)
       a.НормаОтМужчины,              -- нижняя граница нормы (мужчины)
       a.НормаПоМужчины,              -- верхняя граница нормы (мужчины)
       a.НормаСтрока,                 -- текстовая норма
       a.Группа,                      -- признак группы
       a.Заключение,                  -- признак заключения
       a.Порядок,                     -- порядок сортировки
       t.ТипМедицинскогоАнализа AS TestTypeName  -- наименование типа из справочника
FROM МедицинскиеАнализы a
LEFT JOIN МедицинскиеАнализыТипы t
  ON a.КодТипаМедицинскогоАнализа = t.КодТипаМедицинскогоАнализа";

    /// <summary>
    /// Выборка справочника типов медицинских исследований.
    /// Используется при заполнении выпадающего списка в форме редактирования.
    /// </summary>
    public const string SELECT_МедицинскиеАнализыТипы = @"
-- Справочник типов исследований
SELECT КодТипаМедицинскогоАнализа AS Id,   -- идентификатор типа
       ТипМедицинскогоАнализа AS Name       -- наименование типа
FROM МедицинскиеАнализыТипы
ORDER BY ТипМедицинскогоАнализа     -- сортировка по алфавиту
";

    /// <summary>
    /// Добавление нового медицинского исследования.
    /// Параметры: TestTypeId, Name, NormMinFemale, NormMaxFemale,
    /// NormMinMale, NormMaxMale, NormString, IsGroup, IsConclusion, Order.
    /// </summary>
    public const string INSERT_МедицинскиеАнализы = @"
-- Добавление нового исследования
INSERT INTO МедицинскиеАнализы (
    КодТипаМедицинскогоАнализа,   -- код типа
    НазваниеАнализа,             -- наименование
    НормаОтЖенщины,              -- нижняя граница нормы (женщины)
    НормаПоЖенщины,              -- верхняя граница нормы (женщины)
    НормаОтМужчины,              -- нижняя граница нормы (мужчины)
    НормаПоМужчины,              -- верхняя граница нормы (мужчины)
    НормаСтрока,                 -- текстовая норма
    Группа,                      -- признак группы
    Заключение,                  -- признак заключения
    Порядок                      -- порядок сортировки
) VALUES (
    @TestTypeId,
    @Name,
    @NormMinFemale,
    @NormMaxFemale,
    @NormMinMale,
    @NormMaxMale,
    @NormString,
    @IsGroup,
    @IsConclusion,
    @Order
)";

    /// <summary>
    /// Обновление существующего медицинского исследования.
    /// Параметры: TestTypeId, Name, NormMinFemale, NormMaxFemale,
    /// NormMinMale, NormMaxMale, NormString, IsGroup, IsConclusion, Order, Id.
    /// </summary>
    public const string UPDATE_МедицинскиеАнализы = @"
-- Обновление исследования
UPDATE МедицинскиеАнализы SET
    КодТипаМедицинскогоАнализа = @TestTypeId,  -- код типа
    НазваниеАнализа = @Name,                    -- наименование
    НормаОтЖенщины = @NormMinFemale,            -- нижняя граница нормы (женщины)
    НормаПоЖенщины = @NormMaxFemale,            -- верхняя граница нормы (женщины)
    НормаОтМужчины = @NormMinMale,              -- нижняя граница нормы (мужчины)
    НормаПоМужчины = @NormMaxMale,              -- верхняя граница нормы (мужчины)
    НормаСтрока = @NormString,                  -- текстовая норма
    Группа = @IsGroup,                          -- признак группы
    Заключение = @IsConclusion,                 -- признак заключения
    Порядок = @Order                             -- порядок сортировки
WHERE КодМедицинскогоАнализа = @Id    -- идентификатор записи
";

    /// <summary>
    /// Удаление медицинского исследования по идентификатору.
    /// Параметры: Id (КодМедицинскогоАнализа).
    /// </summary>
    public const string DELETE_МедицинскиеАнализы = @"
-- Удаление исследования
DELETE FROM МедицинскиеАнализы
WHERE КодМедицинскогоАнализа = @Id    -- идентификатор записи
";

    /// <summary>Типы оборудования для меню с фильтром и порядком из доверенного SQL-билдера.</summary>
    public const string SELECT_ТипыОборудованияДляМеню = @"
SELECT КодТипаОборудования, -- идентификатор типа
       ТипОборудования, -- русское наименование
       ТипОборудованияЛат, -- латинское наименование
       MenuName -- отображаемое наименование
FROM (" + SOURCE_ТипыОборудованияДляМеню + @") AS MenuTypes
WHERE {0}
ORDER BY {1}";

    /// <summary>Отображаемые значения колонки названия меню. {0}: WHERE из доверенного билдера.</summary>
    public const string SELECT_НазванияТиповОборудованияДляМеню = @"
SELECT DISTINCT TOP (@MenuLimit) NULLIF(MenuName, N'') AS MenuValue -- наименование или пустое значение
FROM (" + SOURCE_ТипыОборудованияДляМеню + @") AS MenuTypes
WHERE {0}
ORDER BY MenuValue";

    /// <summary>Языковая проекция названия меню. Параметры: MenuPrefersRussian, MenuNonBlankPattern.</summary>
    private const string SOURCE_ТипыОборудованияДляМеню = @"
SELECT КодТипаОборудования, -- идентификатор типа
       ТипОборудования, -- русское наименование
       ТипОборудованияЛат, -- латинское наименование
       CASE WHEN @MenuPrefersRussian = 0
                 AND ТипОборудованияЛат COLLATE Latin1_General_BIN2 LIKE @MenuNonBlankPattern
            THEN ТипОборудованияЛат
            ELSE ТипОборудования
       END AS MenuName -- отображаемое наименование с русским резервом
FROM dbo.ТипыОборудования
";

    /// <summary>
    /// Поиск типов оборудования по наименованию. Параметры: Search, LimitPlusOne, SortByName.
    /// </summary>
    public const string SELECT_ТипыОборудованияДляВыбора = @"
SELECT TOP (@LimitPlusOne)
       КодТипаОборудования,          -- идентификатор типа
       ТипОборудования,              -- наименование типа
       ТипОборудованияЛат,           -- наименование на английском языке
       SNобязателен,                 -- обязательность серийного номера
       БезТочногоРасположения,       -- признак отсутствия точного расположения
       ЕстьХарактеристикиКомпьютера, -- признак характеристик компьютера
       ЕстьХарактеристикиМонитора,   -- признак характеристик монитора
       ЕстьХарактеристикиSIM,        -- признак характеристик SIM-карты
       ЕстьХарактеристикиSoft,       -- признак программного обеспечения
       ЕстьТелефонныйНомер,          -- признак телефонного номера
       ЕстьMACадрес,                 -- максимальное количество MAC-адресов
       ЕстьСетевоеИмя                -- признак сетевого имени
FROM ТипыОборудования
WHERE @Search = '' OR ТипОборудования LIKE '%' + @Search + '%'
ORDER BY CASE WHEN @SortByName = 1 THEN ТипОборудования END,
         CASE WHEN @SortByName = 0 THEN КодТипаОборудования END";

    /// <summary>
    /// Тип оборудования по идентификатору. Параметр: Id.
    /// </summary>
    public const string SELECT_ТипОборудованияПоИдентификатору = @"
SELECT КодТипаОборудования,          -- идентификатор типа
       ТипОборудования,              -- наименование типа
       ТипОборудованияЛат,           -- наименование на английском языке
       SNобязателен,                 -- обязательность серийного номера
       БезТочногоРасположения,       -- признак отсутствия точного расположения
       ЕстьХарактеристикиКомпьютера, -- признак характеристик компьютера
       ЕстьХарактеристикиМонитора,   -- признак характеристик монитора
       ЕстьХарактеристикиSIM,        -- признак характеристик SIM-карты
       ЕстьХарактеристикиSoft,       -- признак программного обеспечения
       ЕстьТелефонныйНомер,          -- признак телефонного номера
       ЕстьMACадрес,                 -- максимальное количество MAC-адресов
       ЕстьСетевоеИмя                -- признак сетевого имени
FROM ТипыОборудования
WHERE КодТипаОборудования = @Id";

    /// <summary>Полная модель оборудования для формы редактирования. Параметр: Id.</summary>
    public const string SELECT_МодельОборудованияДляРедактирования = @"
SELECT m.КодМоделиОборудования, -- идентификатор модели
       m.МодельОборудования,    -- наименование модели
       m.КодТипаОборудования,   -- идентификатор типа
       NULLIF(m.КодРесурса, 0) AS КодРесурса, -- идентификатор ресурса
       m.PN,                    -- Part Number
       m.CPU,                   -- процессор
       CONVERT(float, m.РазмерМонитора) AS РазмерМонитора, -- диагональ монитора
       m.КодТипаПамяти,         -- тип памяти
       CONVERT(int, m.БанковПамяти) AS БанковПамяти, -- количество банков памяти
       CONVERT(bit, m.Мультимедиа) AS Мультимедиа, -- признак мультимедиа
       CONVERT(int, m.Net) AS Net, -- количество сетевых интерфейсов
       m.НазваниеNet,           -- название сетевого интерфейса
       m.Драйвер,               -- сведения о драйвере
       m.Ресурс,                -- срок службы
       m.ШаблонТелефона,        -- шаблон телефона
       m.Примечания,            -- примечания
       m.Изменил,               -- идентификатор изменившего сотрудника
       m.Изменено,              -- дата последнего изменения
       e.Сотрудник AS ChangedByName -- имя изменившего сотрудника
FROM МоделиОборудования m
LEFT JOIN Сотрудники e ON e.КодСотрудника = m.Изменил
WHERE m.КодМоделиОборудования = @Id";

    /// <summary>Проверка дубликата пары «модель + PN». Параметры: Id, Name, PartNumber.</summary>
    public const string SELECT_МодельОборудования_EXISTS = @"
IF EXISTS (SELECT 1 FROM МоделиОборудования
           WHERE КодМоделиОборудования <> @Id
             AND МодельОборудования = @Name
             AND PN = @PartNumber)
    SELECT 1; -- дубликат существует
ELSE
    SELECT 0; -- дубликат отсутствует";

    /// <summary>Количество всего оборудования модели. Параметр: Id.</summary>
    public const string SELECT_ID_КоличествоОборудованияМодели = @"
SELECT COUNT(*) AS N, -- общее количество оборудования
       COALESCE(SUM(CASE WHEN Списано IS NULL THEN 0 ELSE 1 END), 0) AS Списанного -- списано
FROM vwОборудование
WHERE КодМоделиОборудования = @Id";

    /// <summary>Количество оборудования при фактической смене типа. Параметры: Id, EquipmentTypeId.</summary>
    public const string SELECT_ID_КоличествоОборудованияМоделиДругогоТипа = @"
SELECT COUNT(*) AS N, -- общее количество оборудования
       COALESCE(SUM(CASE WHEN Списано IS NULL THEN 0 ELSE 1 END), 0) AS Списанного -- списано
FROM vwОборудование
WHERE КодМоделиОборудования = @Id
  AND EXISTS (SELECT 1 FROM МоделиОборудования
              WHERE КодМоделиОборудования = @Id
                AND КодТипаОборудования <> @EquipmentTypeId)";

    private const string INSERT_МоделиОборудования_Поля = @"
INSERT INTO МоделиОборудования (
    КодРесурса,         -- ресурс
    КодТипаОборудования,-- тип оборудования
    МодельОборудования, -- наименование модели
    PN,                 -- Part Number
    CPU,                -- процессор
    РазмерМонитора,     -- диагональ монитора
    КодТипаПамяти,      -- тип памяти
    БанковПамяти,       -- количество банков памяти
    Мультимедиа,        -- признак мультимедиа
    Net,                -- количество сетевых интерфейсов
    НазваниеNet,        -- название сетевого интерфейса
    Драйвер,            -- сведения о драйвере
    Ресурс,             -- срок службы
    ШаблонТелефона,     -- шаблон телефона
    Примечания          -- примечания
) VALUES (
    @ResourceId, @EquipmentTypeId, @Name, @PartNumber, @Cpu, @MonitorSize,
    @MemoryTypeId, @MemoryBanks, @IsMultimedia, @NetworkInterfaces, @NetworkName,
    @Driver, @LifeTime, N'', @Description);";

    /// <summary>Создание модели оборудования с возвратом идентификатора.</summary>
    public const string INSERT_МоделиОборудования = INSERT_МоделиОборудования_Поля + @"
SELECT CAST(@@IDENTITY AS int) AS Id; -- идентификатор созданной модели";

    private const string UPDATE_МоделиОборудования_Поля = @"
UPDATE МоделиОборудования SET
    КодРесурса = @ResourceId,              -- ресурс
    КодТипаОборудования = @EquipmentTypeId,-- тип оборудования
    МодельОборудования = @Name,            -- наименование модели
    PN = @PartNumber,                      -- Part Number
    CPU = @Cpu,                            -- процессор
    РазмерМонитора = @MonitorSize,         -- диагональ монитора
    КодТипаПамяти = @MemoryTypeId,         -- тип памяти
    БанковПамяти = @MemoryBanks,           -- количество банков памяти
    Мультимедиа = @IsMultimedia,           -- признак мультимедиа
    Net = @NetworkInterfaces,              -- количество сетевых интерфейсов
    НазваниеNet = @NetworkName,            -- название сетевого интерфейса
    Драйвер = @Driver,                     -- сведения о драйвере
    Ресурс = @LifeTime,                    -- срок службы
    Примечания = @Description              -- примечания";

    private const string UPDATE_МоделиОборудования_ИсходнаяВерсия = @"
WHERE КодМоделиОборудования = @Id
  AND КодТипаОборудования = @ExpectedTypeId
  AND (Изменено = @ExpectedChangedAt OR (Изменено IS NULL AND @ExpectedChangedAt IS NULL))";

    private const string UPDATE_МоделиОборудования_ИсходныйШаблон = @"
  AND DATALENGTH(ISNULL(CONVERT(nvarchar(max), ШаблонТелефона), N'')) = DATALENGTH(@ExpectedPhoneTemplate)
  AND CONVERT(varbinary(max), ISNULL(CONVERT(nvarchar(max), ШаблонТелефона), N''))
      = CONVERT(varbinary(max), @ExpectedPhoneTemplate)";

    private const string UPDATE_МоделиОборудования_Результат = @";
SELECT @@ROWCOUNT; -- число изменённых строк";

    /// <summary>Обновляет поля модели по исходным типу и версии, сохраняя отдельный шаблон.</summary>
    public const string UPDATE_МоделиОборудования = UPDATE_МоделиОборудования_Поля +
        UPDATE_МоделиОборудования_ИсходнаяВерсия + UPDATE_МоделиОборудования_Результат;

    /// <summary>При смене типа на отличный от IP-телефона очищает только тот шаблон, который видел пользователь.</summary>
    public const string UPDATE_МоделиОборудования_ОчиститьШаблон = UPDATE_МоделиОборудования_Поля + @"
    , ШаблонТелефона = N'' -- очистка при смене типа" +
        UPDATE_МоделиОборудования_ИсходнаяВерсия + @"
  AND КодТипаОборудования <> @EquipmentTypeId
  AND @EquipmentTypeId <> @PhoneEquipmentTypeId" +
        UPDATE_МоделиОборудования_ИсходныйШаблон + UPDATE_МоделиОборудования_Результат;

    /// <summary>Обновляет только шаблон по исходной версии и тексту сохранённой модели IP-телефона.</summary>
    public const string UPDATE_МоделиОборудования_ШаблонТелефона = @"
UPDATE МоделиОборудования SET
    ШаблонТелефона = @PhoneTemplate -- шаблон настройки телефона" +
        UPDATE_МоделиОборудования_ИсходнаяВерсия + @"
  AND КодТипаОборудования = @PhoneEquipmentTypeId" +
        UPDATE_МоделиОборудования_ИсходныйШаблон + UPDATE_МоделиОборудования_Результат;

    /// <summary>Список типов памяти.</summary>
    public const string SELECT_ТипыПамяти = @"
SELECT КодТипаПамяти, -- идентификатор типа памяти
       ТипПамяти      -- наименование типа памяти
FROM ТипыПамяти
ORDER BY ТипПамяти";

    /// <summary>Поиск ресурсов. Параметры: Search, LimitPlusOne.</summary>
    public const string SELECT_РесурсыДляВыбора = @"
SELECT TOP (@LimitPlusOne)
       КодРесурса, -- идентификатор ресурса
       ISNULL(NULLIF(РесурсРус, ''), '#' + CONVERT(varchar, КодРесурса)) AS РесурсРус -- наименование
FROM Ресурсы
WHERE @Search = '' OR РесурсРус LIKE '%' + @Search + '%'
ORDER BY РесурсРус";

    /// <summary>Ресурс по идентификатору. Параметр: Id.</summary>
    public const string SELECT_РесурсПоИдентификатору = @"
SELECT КодРесурса, -- идентификатор ресурса
       ISNULL(NULLIF(РесурсРус, ''), '#' + CONVERT(varchar, КодРесурса)) AS РесурсРус -- наименование
FROM Ресурсы
WHERE КодРесурса = @Id";

    /// <summary>Проверка роли текущего пользователя с учётом замещений. Параметр: RoleId.</summary>
    public const string SELECT_ТекущийПользовательИмеетРоль = @"
IF EXISTS (SELECT 1 FROM fn_ТекущиеРоли() WHERE КодРоли = @RoleId)
    SELECT 1; -- роль доступна текущему пользователю
ELSE
    SELECT 0; -- роль отсутствует";

    /// <summary>Проверка глобальной роли текущего пользователя. Параметр: RoleId.</summary>
    public const string SELECT_ТекущийПользовательИмеетГлобальнуюРоль = @"
IF EXISTS (SELECT 1 FROM fn_ТекущиеРоли() WHERE КодРоли = @RoleId AND КодЛица = 0)
    SELECT 1; -- глобальная роль доступна текущему пользователю
ELSE
    SELECT 0; -- глобальная роль отсутствует";

    /// <summary>Проверка роли текущего пользователя только для конкретного лица. Параметры: RoleId, PersonId.</summary>
    public const string SELECT_ТекущийПользовательИмеетРольТолькоПоЛицу = @"
IF EXISTS (SELECT 1 FROM fn_ТекущиеРоли() WHERE КодРоли = @RoleId AND КодЛица = @PersonId)
    SELECT 1; -- роль доступна для конкретного лица
ELSE
    SELECT 0; -- роль для конкретного лица отсутствует";

    /// <summary>Снимок effective roles текущего пользователя для отображения формы.</summary>
    public const string SELECT_ТекущиеРолиДляСотрудника = @"
SELECT КодРоли AS RoleId, -- идентификатор роли
       КодЛица AS PersonId -- область лица; 0 означает глобальную роль
FROM fn_ТекущиеРоли()";

    /// <summary>
    /// Поиск моделей с необязательным фильтром типа. Параметры: EquipmentTypeId, Search, LimitPlusOne.
    /// </summary>
    public const string SELECT_МоделиОборудованияДляВыбора = @"
SELECT TOP (@LimitPlusOne)
       m.КодМоделиОборудования, -- идентификатор модели
       m.МодельОборудования,    -- наименование модели
       m.КодТипаОборудования,   -- идентификатор типа
       NULLIF(m.КодРесурса, 0) AS КодРесурса, -- идентификатор ресурса
       m.PN,                    -- Part Number
       m.CPU,                   -- процессор
       CONVERT(float, m.РазмерМонитора) AS РазмерМонитора, -- диагональ
       m.КодТипаПамяти,         -- идентификатор типа памяти
       CONVERT(int, m.БанковПамяти) AS БанковПамяти, -- количество банков
       CONVERT(bit, m.Мультимедиа) AS Мультимедиа, -- признак мультимедиа
       CONVERT(int, m.Net) AS Net, -- количество сетевых интерфейсов
       m.НазваниеNet,           -- название сетевого интерфейса
       m.Драйвер,               -- сведения о драйвере
       m.Ресурс,                -- ресурс модели
       m.ШаблонТелефона,        -- шаблон конфигурации телефона
       m.Примечания,            -- примечания модели
       mt.ТипПамяти AS ТипПамяти -- название типа памяти
FROM МоделиОборудования m
LEFT JOIN ТипыПамяти mt ON mt.КодТипаПамяти = m.КодТипаПамяти
WHERE (@EquipmentTypeId IS NULL OR m.КодТипаОборудования = @EquipmentTypeId)
  AND (@Search = '' OR m.МодельОборудования LIKE '%' + @Search + '%')
ORDER BY m.МодельОборудования";

    /// <summary>
    /// Полная модель оборудования по идентификатору. Параметр: Id.
    /// </summary>
    public const string SELECT_МодельОборудованияПоИдентификатору = @"
SELECT m.КодМоделиОборудования, -- идентификатор модели
       m.МодельОборудования,    -- наименование модели
       m.КодТипаОборудования,   -- идентификатор типа
       NULLIF(m.КодРесурса, 0) AS КодРесурса, -- идентификатор ресурса
       m.PN,                    -- Part Number
       m.CPU,                   -- процессор
       CONVERT(float, m.РазмерМонитора) AS РазмерМонитора, -- диагональ
       m.КодТипаПамяти,         -- идентификатор типа памяти
       CONVERT(int, m.БанковПамяти) AS БанковПамяти, -- количество банков
       CONVERT(bit, m.Мультимедиа) AS Мультимедиа, -- признак мультимедиа
       CONVERT(int, m.Net) AS Net, -- количество сетевых интерфейсов
       m.НазваниеNet,           -- название сетевого интерфейса
       m.Драйвер,               -- сведения о драйвере
       m.Ресурс,                -- ресурс модели
       m.ШаблонТелефона,        -- шаблон конфигурации телефона
       m.Примечания,            -- примечания модели
       mt.ТипПамяти AS ТипПамяти -- название типа памяти
FROM МоделиОборудования m
LEFT JOIN ТипыПамяти mt ON mt.КодТипаПамяти = m.КодТипаПамяти
WHERE m.КодМоделиОборудования = @Id";

    /// <summary>
    /// Поиск сотрудников по русскому и английскому имени. Параметры: Search, LimitPlusOne.
    /// </summary>
    public const string SELECT_СотрудникиДляВыбора = @"
SELECT TOP (@LimitPlusOne)
       КодСотрудника,  -- идентификатор сотрудника
       Сотрудник,      -- отображаемое имя
       Employee,       -- имя на английском языке
       Состояние       -- статус сотрудника
FROM Сотрудники
WHERE @Search = ''
   OR Сотрудник LIKE '%' + @Search + '%'
   OR Employee LIKE '%' + @Search + '%'
ORDER BY Сотрудник";

    /// <summary>
    /// Сотрудник по идентификатору. Параметр: Id.
    /// </summary>
    public const string SELECT_СотрудникПоИдентификатору = @"
SELECT S.КодСотрудника,  -- идентификатор сотрудника
       S.Сотрудник,      -- отображаемое имя
       S.Employee,       -- имя на английском языке
       S.Состояние,      -- статус сотрудника
       S.КодЛица,        -- связанное физическое лицо
       S.КодОбщегоСотрудника, -- общий сотрудник группы
       S.КодЛицаЗаказчика, -- организация сотрудника
       ISNULL(O.Кличка, '') AS Организация -- название организации сотрудника
FROM Сотрудники S
LEFT JOIN ЛицаЗаказчики O ON O.КодЛица = S.КодЛицаЗаказчика
WHERE S.КодСотрудника = @Id";

    /// <summary>Текущий сотрудник при совпадении Windows и SQL principal. Параметр: WindowsPrincipal.</summary>
    public const string SELECT_ТекущийСотрудникПоPrincipal = @"
SELECT КодСотрудника, -- идентификатор сотрудника
       Сотрудник, -- отображаемое имя
       Employee, -- английское имя
       Язык, -- сохранённый язык сотрудника
       КодЛицаЗаказчика -- организация
FROM Сотрудники
WHERE SID = SUSER_SID() AND @WindowsPrincipal = SUSER_SNAME()";

    /// <summary>
    /// Базовый запрос сотрудников для серверного поиска, сортировки и пагинации ClayGrid.
    /// </summary>
    public const string SELECT_СотрудникиДляПоиска = @"
SELECT КодСотрудника AS Id,  -- идентификатор сотрудника
       Сотрудник AS Name,    -- отображаемое имя
       Employee AS NameEn    -- имя на английском языке
FROM Сотрудники";

    /// <summary>Поиск сотрудников штатной процедурой Справочника.</summary>
    public const string SP_Сотрудники_Поиск = "dbo.sp_Сотрудники_Поиск";

    /// <summary>Только для явно ограниченного вызова поиска. Приоритет перед локальной пагинацией списка.</summary>
    internal const string EmployeeCandidates = """
        SELECT e.КодСотрудника AS Id,
          CASE WHEN EXISTS(SELECT 1 FROM dbo.vwКоллегиПодчинённые k WHERE k.КодСотрудника=e.КодСотрудника)
            THEN 1 ELSE 0 END AS Colleague
        FROM dbo.Сотрудники e
        WHERE e.КодСотрудника IN @Ids
          AND (@Company IS NULL OR e.КодЛицаЗаказчика=@Company)
          AND (@Login=0 OR e.Login<>'' OR EXISTS
            (SELECT 1 FROM dbo.Сотрудники x WHERE x.КодОбщегоСотрудника=e.КодСотрудника AND x.Login<>''));
        """;

    /// <summary>Имена выбранных сотрудников по списку кодов.</summary>
    internal const string SELECT_СотрудникиДляПоискаПоСписку = """
        SELECT КодСотрудника AS Id, -- идентификатор сотрудника
               Сотрудник AS Name -- отображаемое имя
        FROM dbo.Сотрудники
        WHERE КодСотрудника IN @Ids
        """;

    /// <summary>Узлы дерева организаций с сотрудниками в поддереве.</summary>
    public const string SELECT_ДеревоПодразделенийСотрудников = """
        SELECT d.КодДолжности AS Id, -- ключ подразделения
               CASE WHEN ISNULL(d.Parent, 0) = 0 THEN l.Кличка ELSE d.Подразделение END AS Name, -- подпись узла
               NULLIF(d.Parent, 0) AS Parent, -- ключ родителя
               d.L AS SortKey -- порядок подразделений
        FROM dbo.vwДолжности d
        INNER JOIN dbo.ЛицаЗаказчики l ON l.КодЛица = d.КодЛица
        WHERE d.Подразделение <> ''
          AND EXISTS (
              SELECT 1 FROM dbo.vwДолжности e
              WHERE e.L BETWEEN d.L AND d.R AND e.R <= d.R AND e.КодСотрудника IS NOT NULL
          )
        """;

    /// <summary>Узлы организаций в порядке вложенных множеств для совместимого клиента дерева.</summary>
    internal const string SELECT_УзлыОрганизаций =
        "SELECT t.Id, t.Name, t.Parent FROM (" + SELECT_ДеревоПодразделенийСотрудников + ") t ORDER BY t.SortKey";

    /// <summary>Создание оборудования и начальных связанных записей. Возвращает output @КодОборудования.</summary>
    public const string SP_Оборудование_Ins = "dbo.sp_Оборудование_Ins";

    /// <summary>Основные сведения оборудования, модель, тип и текущие связи. Параметр: Id.</summary>
    public const string SELECT_ID_Оборудование = @"
SELECT E.КодОборудования,       -- идентификатор оборудования
       E.КодМоделиОборудования, -- идентификатор модели
       M.КодТипаОборудования,   -- идентификатор типа
       M.МодельОборудования,    -- название модели
       M.PN,                    -- парт-номер модели
       T.ТипОборудования,       -- название типа
       E.SN,                    -- серийный номер
       E.ПодключенаКамера,      -- признак подключённой камеры
       E.Списано,               -- дата и время списания UTC
       E.КодДокументаСписания,  -- документ списания
       E.СетевоеИмя,            -- сетевое имя
       E.MACадрес,              -- основной MAC-адрес
       E.MACадрес2,             -- второй MAC-адрес
       E.MACадресILO,           -- MAC-адрес ILO
       E.Примечания,            -- примечания оборудования
       E.КодЛицаВладельца,      -- владелец
       E.КодЛицаАрендатора,     -- арендатор
       E.КодЛицаПоставщика,     -- поставщик
       E.КодПулаТелефонов,      -- телефонный пул
       E.КодДокументаПоступления, -- документ поступления ОУ
       E.Изменил,               -- сотрудник последнего изменения
       E.Изменено,              -- время последнего изменения UTC
       R.КодРасположения,       -- последнее расположение
       S.КодСотрудника,         -- текущий ответственный
       CH.ФИО AS ИзменилФИО     -- ФИО изменившего сотрудника
FROM vwОборудование E
INNER JOIN МоделиОборудования M ON M.КодМоделиОборудования = E.КодМоделиОборудования
INNER JOIN ТипыОборудования T ON T.КодТипаОборудования = M.КодТипаОборудования
LEFT JOIN ОборудованиеРасположение R ON R.КодОборудования = E.КодОборудования
     AND NOT EXISTS (SELECT 1 FROM ОборудованиеРасположение X
                     WHERE X.КодОборудования = R.КодОборудования AND X.От > R.От)
LEFT JOIN ОборудованиеСотрудников S ON S.КодОборудования = E.КодОборудования AND S.До IS NULL
LEFT JOIN Сотрудники CH ON CH.КодСотрудника = E.Изменил
WHERE E.КодОборудования = @Id";

    /// <summary>Фактический тип выбранной модели и правила сохранения основной карточки. Параметр: ModelId.</summary>
    public const string SELECT_МодельОборудованияТипДляСохранения = @"
SELECT T.КодТипаОборудования, -- фактический тип модели
       T.SNобязателен,        -- обязательность серийного номера
       T.ЕстьMACадрес         -- максимальное количество MAC-адресов
FROM МоделиОборудования M
INNER JOIN ТипыОборудования T ON M.КодТипаОборудования = T.КодТипаОборудования
WHERE M.КодМоделиОборудования = @ModelId";

    /// <summary>Обновление 15 основных полей оборудования. Параметры соответствуют одноимённым колонкам.</summary>
    public const string UPDATE_Оборудование = @"
UPDATE vwОборудование
SET SN = @SN, -- серийный номер
    ПодключенаКамера = @ПодключенаКамера, -- признак камеры
    Списано = @Списано, -- дата и время списания UTC
    КодДокументаСписания = @КодДокументаСписания, -- документ списания
    СетевоеИмя = @СетевоеИмя, -- сетевое имя
    MACадрес = @MACадрес, -- основной MAC-адрес
    MACадрес2 = @MACадрес2, -- второй MAC-адрес
    MACадресILO = @MACадресILO, -- MAC-адрес ILO
    Примечания = @Примечания, -- примечания
    КодЛицаВладельца = @КодЛицаВладельца, -- владелец
    КодЛицаАрендатора = @КодЛицаАрендатора, -- арендатор
    КодЛицаПоставщика = @КодЛицаПоставщика, -- поставщик
    КодПулаТелефонов = @КодПулаТелефонов, -- телефонный пул
    КодМоделиОборудования = @КодМоделиОборудования, -- модель
    КодДокументаПоступления = @КодДокументаПоступления -- документ поступления ОУ
WHERE КодОборудования = @КодОборудования
  AND Изменено = @ИсходноеИзменено";

    /// <summary>Данные оборудования для копирования. Параметр: Id.</summary>
    public const string SELECT_ОборудованиеДляКопирования = @"
SELECT КодТипаОборудования,  -- идентификатор типа
       КодМоделиОборудования, -- идентификатор модели
       КодЛицаВладельца,      -- идентификатор владельца
       КодРасположения        -- идентификатор расположения
FROM vwОборудованиеСписок
WHERE КодОборудования = @Id";

    /// <summary>Проверка роли текущего пользователя для всех лиц или конкретного лица. Параметры: RoleId, PersonId.</summary>
    public const string SELECT_ТекущийПользовательИмеетРольПоЛицу = @"
IF EXISTS (SELECT 1 FROM fn_ТекущиеРоли() WHERE КодРоли = @RoleId AND КодЛица IN (0, @PersonId))
    SELECT 1; -- роль доступна текущему пользователю
ELSE
    SELECT 0; -- роль отсутствует";

    /// <summary>Признак ведения бухгалтерского учёта лицом. Параметр: PersonId.</summary>
    public const string SELECT_ЛицоВедетБухгалтерскийУчет = @"
SELECT CONVERT(int, dbo.fn_БухгалтерскийУчет(@PersonId)); -- 1, если лицо ведёт бухгалтерский учёт";

    /// <summary>Поиск лиц в базе справочников.</summary>
    public const string SP_Лица_Поиск = "dbo.sp_Лица_Поиск";

    /// <summary>Полный поиск лиц с подсчётом и страницей на SQL Server. Параметр {0}: разрешённый ORDER BY.</summary>
    public const string EXEC_PersonSearchPage = """
        CREATE TABLE #PersonSearch (
            КодЛица int NOT NULL, -- идентификатор лица
            Кличка nvarchar(1000) NULL, -- псевдоним лица
            ИНН nvarchar(50) NULL -- ИНН лица
        );
        INSERT INTO #PersonSearch (КодЛица, Кличка, ИНН)
        EXEC dbo.sp_Лица_Поиск
            @Search = @Search,
            @PersonWhereSearch = @PersonWhereSearch,
            @PersonHowSearch = @PersonHowSearch,
            @PersonType = @PersonType,
            @PersonBProject = @PersonBProject,
            @PersonSubBProject = @PersonSubBProject,
            @PersonAllBProject = @PersonAllBProject,
            @PersonCheck = @PersonCheck,
            @PersonOPForma = @PersonOPForma,
            @PersonThemes = @PersonThemes,
            @PersonUsers = @PersonUsers,
            @PersonSubThemes = @PersonSubThemes,
            @PersonArea = @PersonArea,
            @PersonTUnion = @PersonTUnion,
            @PersonLink = @PersonLink,
            @PersonLinkType = @PersonLinkType,
            @PersonLinkValidAt = @PersonLinkValidAt,
            @PersonSignType = @PersonSignType,
            @PersonValidAt = @PersonValidAt,
            @PersonForSend = @PersonForSend,
            @PersonAdvSearch = @PersonAdvSearch,
            @PersonSelectTop = @PersonSelectTop,
            @PersonEmployee = @PersonEmployee;
        SELECT COUNT(*) FROM #PersonSearch; -- общее число совпадений
        SELECT КодЛица, Кличка, ИНН FROM (
            SELECT КодЛица, Кличка, ИНН,
                   ROW_NUMBER() OVER (ORDER BY {0}) AS __row
            FROM #PersonSearch
        ) ranked
        WHERE __row BETWEEN @__start AND @__end
        ORDER BY __row;
        """;

    /// <summary>Проверяет выбранный ID за одно выполнение процедуры с исходными фильтрами. Параметр: PersonId.</summary>
    public const string EXEC_PersonSearchCanSelect = """
        CREATE TABLE #PersonSearch (
            КодЛица int NOT NULL, -- идентификатор лица
            Кличка nvarchar(1000) NULL, -- псевдоним лица
            ИНН nvarchar(50) NULL -- ИНН лица
        );
        INSERT INTO #PersonSearch (КодЛица, Кличка, ИНН)
        EXEC dbo.sp_Лица_Поиск
            @Search = @Search,
            @PersonWhereSearch = @PersonWhereSearch,
            @PersonHowSearch = @PersonHowSearch,
            @PersonType = @PersonType,
            @PersonBProject = @PersonBProject,
            @PersonSubBProject = @PersonSubBProject,
            @PersonAllBProject = @PersonAllBProject,
            @PersonCheck = @PersonCheck,
            @PersonOPForma = @PersonOPForma,
            @PersonThemes = @PersonThemes,
            @PersonUsers = @PersonUsers,
            @PersonSubThemes = @PersonSubThemes,
            @PersonArea = @PersonArea,
            @PersonTUnion = @PersonTUnion,
            @PersonLink = @PersonLink,
            @PersonLinkType = @PersonLinkType,
            @PersonLinkValidAt = @PersonLinkValidAt,
            @PersonSignType = @PersonSignType,
            @PersonValidAt = @PersonValidAt,
            @PersonForSend = @PersonForSend,
            @PersonAdvSearch = @PersonAdvSearch,
            @PersonSelectTop = @PersonSelectTop,
            @PersonEmployee = @PersonEmployee;
        SELECT CASE WHEN EXISTS (
            SELECT 1 FROM #PersonSearch WHERE КодЛица = @PersonId -- проверяемый идентификатор
        ) THEN 1 ELSE 0 END;
        """;

    /// <summary>Краткие сведения лица для подсказки. Параметр: PersonId.</summary>
    public const string SELECT_PersonInfo = """
        SELECT КодЛица AS Id, -- идентификатор лица
               Кличка AS Name, -- псевдоним
               ТипЛица AS CardType, -- вид лица
               КодТерритории AS TerritoryId -- страна для локализации ОГРН/ГРН
        FROM dbo.vwЛица
        WHERE КодЛица = @PersonId
        """;

    /// <summary>Контакты лица для краткой подсказки. Параметр: кодЛица.</summary>
    public const string SP_PersonInfoContacts = "dbo.sp_Лица_Контакты";

    /// <summary>До двух сотрудников лица для выбора явного EmployeeId либо обнаружения неоднозначности. Параметры: PersonId, EmployeeId.</summary>
    public const string SELECT_PersonInfoEmployee = """
        SELECT TOP (2) КодСотрудника AS Id, -- идентификатор сотрудника
               Сотрудник AS Name -- отображаемое имя
        FROM dbo.Сотрудники
        WHERE КодЛица = @PersonId
          AND (@EmployeeId IS NULL OR КодСотрудника = @EmployeeId)
        """;

    /// <summary>Динамическое меню досье. Параметры: КодЛица, ТипЛица.</summary>
    public const string SP_PersonDossierMenu = "dbo.sp_Лица_Досье_$Меню";

    /// <summary>Контекст секций досье. Параметры: КодЛица, Версия, DateOld.</summary>
    public const string SP_PersonDossierContext = "dbo.sp_Лица_Досье_Context";

    /// <summary>Контекст пакета записи типов для передачи SQL-ошибки с параметрами.</summary>
    internal const string BATCH_PersonTypeWrite = "Атомарная запись разности типов лица";

    /// <summary>Блокируемый набор назначений лица; Visible относится только к vwТипыЛицСотрудника.</summary>
    internal const string SELECT_PersonTypeWriteCurrent = """
        SELECT l.КодТипаЛица AS TypeId, -- тип лица
               l.Сотрудник AS EmployeeId, -- 0 — обычное назначение, остальное — служебное
               CONVERT(bit, CASE WHEN p.КодТипаЛица IS NULL THEN 0 ELSE 1 END) AS Visible -- видимость сотруднику
        FROM dbo.Лица_ТипыЛиц l WITH (UPDLOCK,HOLDLOCK)
        LEFT JOIN dbo.vwТипыЛицСотрудника p ON p.КодТипаЛица=l.КодТипаЛица
        WHERE l.КодЛица=@PersonId
        """;

    /// <summary>Допустимость каждого желаемого типа проверяется по видимому представлению.</summary>
    internal const string SELECT_PersonTypeWriteAllowed = """
        SELECT DISTINCT p.КодТипаЛица -- разрешённый тип
        FROM dbo.vwТипыЛицСотрудника p
        WHERE p.КодТипаЛица IN @Desired
        """;

    /// <summary>WhatDo: 1 — назначить, 2 — снять. Параметры: КодЛица, КодТипаЛица, WhatDo.</summary>
    internal const string SP_PersonTypeWrite = "dbo.sp_Лица_InsDel_ТипыЛиц";

    /// <summary>Контекст транзакционной замены ответственных.</summary>
    internal const string BATCH_ResponsibleMerge = "Атомарная замена ответственных сотрудников";

    /// <summary>Текущие пары лица и их Личное под блокировкой до завершения разности.</summary>
    internal const string SELECT_ResponsibleWriteCurrent = """
        SELECT КодСотрудника AS EmployeeId, -- сотрудник в паре
               Личное AS Personal -- существующий признак сохраняется без UPDATE неизменённой пары
        FROM dbo.vwЛица_Сотрудники WITH (UPDLOCK,HOLDLOCK)
        WHERE КодЛица=@PersonId
        """;

    /// <summary>Допустимые сотрудники по Инвентаризации, без принятия несуществующих ID.</summary>
    internal const string SELECT_ResponsibleEmployeesAllowed = """
        SELECT e.КодСотрудника -- существующий сотрудник
        FROM dbo.vwЛица p
        CROSS JOIN Инвентаризация.dbo.Сотрудники e
        WHERE p.КодЛица = @PersonId AND dbo.fn_Лица_УровеньДоступа(p.КодЛица) >= 2
          AND e.КодСотрудника IN @Desired
        """;

    /// <summary>Удаление только одной явно снятой пары.</summary>
    internal const string DELETE_ResponsibleEmployee = """
        DELETE dbo.vwЛица_Сотрудники
        WHERE КодЛица=@PersonId AND КодСотрудника=@EmployeeId
        """;

    /// <summary>Добавление новой пары; текущие строки заблокированы внешней транзакцией.</summary>
    internal const string INSERT_ResponsibleEmployee = """
        INSERT dbo.vwЛица_Сотрудники (КодЛица,КодСотрудника)
        SELECT @PersonId,@EmployeeId
        WHERE NOT EXISTS (SELECT 1 FROM dbo.vwЛица_Сотрудники WITH (UPDLOCK,HOLDLOCK)
                          WHERE КодЛица=@PersonId AND КодСотрудника=@EmployeeId)
        """;

    /// <summary>Личное изменяется только у одной существующей пары.</summary>
    internal const string UPDATE_ResponsiblePersonal = """
        UPDATE dbo.vwЛица_Сотрудники
        SET Личное=@Personal -- новый признак только выбранного сотрудника
        WHERE КодЛица=@PersonId AND КодСотрудника=@EmployeeId
        """;

    /// <summary>DS_person. Ближайший свободный диапазон карточек; До остаётся исключительной. Параметры: PersonId, From, To.</summary>
    internal const string SELECT_PersonCardFreePeriod = """
        DECLARE @От datetime = CONVERT(datetime,ISNULL(@From,'19800101'));
        DECLARE @До datetime = CONVERT(datetime,ISNULL(@To,'20500101'));
        SET NOCOUNT ON;
        -- Даты без времени сравниваются без сдвига часового пояса.
        SET @От=CONVERT(datetime,CONVERT(date,@От));
        SET @До=CONVERT(datetime,CONVERT(date,@До));
        IF @От>=@До RAISERROR(N'Дата начала действия реквизитов не может быть больше даты их окончания!',12,1);
        DECLARE @ДиапазоныДат TABLE(От datetime,До datetime);
        DECLARE @ОтMin datetime,@ДоMin datetime;
        INSERT @ДиапазоныДат SELECT От,До FROM dbo.vwКарточкиЮрЛиц WHERE КодЛица=@PersonId AND От<До;
        IF @@ROWCOUNT=0 INSERT @ДиапазоныДат SELECT От,До FROM dbo.vwКарточкиФизЛиц WHERE КодЛица=@PersonId AND От<До;
        WHILE EXISTS(SELECT 1 FROM @ДиапазоныДат WHERE От < @До AND До > @От)
        BEGIN
            -- Сначала самый ранний, а при равном начале самый длинный пересекающийся диапазон.
            SELECT TOP (1) @ОтMin=От,@ДоMin=До FROM @ДиапазоныДат
            WHERE От < @До AND До > @От
            ORDER BY От,До DESC;
            -- Свободное место перед занятым диапазоном заканчивается его началом.
            IF @От<@ОтMin BEGIN SET @До=@ОтMin BREAK; END;
            -- Начало внутри занятого диапазона переносится за его исключительное окончание.
            SET @От=@ДоMin;
            DELETE @ДиапазоныДат WHERE От=@ОтMin AND До=@ДоMin;
        END;
        SELECT @PersonId AS PersonId, -- код лица
               CASE WHEN @От<@До THEN 1 ELSE 0 END AS Valid, -- непустой интервал
               @От AS [From], -- включительное начало
               @До AS [To]; -- исключительное окончание
        """;

    /// <summary>Последняя актуальность контактов с фактическим сотрудником и UTC-датой.</summary>
    internal const string SELECT_ContactActual = """
        SELECT TOP (1) c.КодЛица AS PersonId, -- лицо
               c.Изменил AS ChangedBy, -- сотрудник, подтвердивший актуальность
               c.Изменено AS ChangedAt, -- UTC-дата подтверждения
               e.Сотрудник AS ChangedByName -- отображаемое имя автора
        FROM dbo.КонтактыАктуальность c
        LEFT JOIN Инвентаризация.dbo.Сотрудники e ON e.КодСотрудника=c.Изменил
        WHERE c.КодЛица=@PersonId
        ORDER BY c.Изменено DESC
        """;

    /// <summary>Одна вставка с фактическим автором и UTC-датой после подтверждения.</summary>
    internal const string INSERT_ContactActual = """
        INSERT dbo.КонтактыАктуальность (КодЛица,Изменил,Изменено)
        SELECT @PersonId,@CurrentEmployeeId,GETUTCDATE()
        WHERE EXISTS (
            SELECT 1 FROM dbo.vwКонтакты c
            LEFT JOIN dbo.vwСвязиЛиц l ON l.КодСвязиЛиц=c.КодСвязиЛиц AND l.КодТипаСвязиЛиц=1
            WHERE c.КодЛица=@PersonId OR l.КодЛицаРодителя=@PersonId OR l.КодЛицаПотомка=@PersonId
        )
        """;

    /// <summary>Доступное физлицо для Natural. Параметр: PersonId.</summary>
    internal const string SELECT_NaturalPerson = """
        SELECT КодЛица AS PersonId, -- код лица
               Кличка AS Nickname, -- псевдоним
               КодБизнесПроекта AS BusinessProjectId, -- бизнес-проект
               КодТерритории AS TerritoryId, -- территория регистрации
               ИНН AS Inn, -- ИНН с ведущими нулями
               ОГРН AS Ogrn, -- ОГРН
               ОКПО AS Okpo, -- ОКПО
               ДатаРождения AS Birthday, -- календарная дата без смещения
               Примечание AS Comment, -- примечание
               Проверено AS Verified, -- исходный серверный признак
               dbo.fn_Лица_УровеньДоступа(КодЛица) AS AccessLevel, -- фактический уровень для диалога
               Изменил AS ChangedBy, -- автор последнего изменения
               Изменено AS ChangedAt -- UTC-дата последнего изменения
        FROM dbo.vwЛица
        WHERE КодЛица=@PersonId AND ТипЛица=2 AND dbo.fn_Лица_УровеньДоступа(КодЛица)>0
        """;

    /// <summary>Выбранная версия физлица. Параметр: CardId.</summary>
    internal const string SELECT_NaturalCard = """
        SELECT КодКарточкиФизЛица AS CardId, -- код версии
               КодЛица AS PersonId, -- владелец версии
               От AS StorageFrom, -- включительное начало
               До AS StorageTo, -- исключительное окончание
               КодОргПравФормы AS IncorporationFormId, -- ОПФ
               ФамилияРус AS LastNameRus, -- фамилия RU
               ИмяРус AS FirstNameRus, -- имя RU
               ОтчествоРус AS MiddleNameRus, -- отчество RU
               ФамилияЛат AS LastNameLat, -- фамилия Lat
               ИмяЛат AS FirstNameLat, -- имя Lat
               ОтчествоЛат AS MiddleNameLat, -- отчество Lat
               Пол AS Sex, -- пол одним символом
               ОКОНХ AS Okonh, -- ОКОНХ
               ОКВЭД AS Okved, -- ОКВЭД
               КПП AS Kpp, -- КПП
               КодЖД AS RwId, -- код железной дороги
               АдресЮридический AS AddressLegal, -- адрес RU
               АдресЮридическийЛат AS AddressLegalLat, -- адрес Lat
               (SELECT COUNT(*) FROM dbo.vwКарточкиФизЛиц versions
                WHERE versions.КодЛица=vwКарточкиФизЛиц.КодЛица) AS CardCount -- число версий владельца
        FROM dbo.vwКарточкиФизЛиц
        WHERE КодКарточкиФизЛица=@CardId AND dbo.fn_Лица_УровеньДоступа(КодЛица)>0
        """;

    /// <summary>Текущая ОПФ лица для Natural по personID.</summary>
    internal const string SELECT_NaturalCurrentForm = """
        SELECT TOP (1) КодОргПравФормы AS Value -- ОПФ текущей версии
        FROM dbo.vwКарточкиФизЛиц
        WHERE КодЛица=@PersonId AND От<=CONVERT(date,GETDATE()) AND До>CONVERT(date,GETDATE())
        ORDER BY От DESC,КодКарточкиФизЛица DESC
        """;

    /// <summary>Исходные ответственные Natural; имена читаются отдельно через DS_user.</summary>
    internal const string SELECT_NaturalResponsibleIds = """
        SELECT КодСотрудника AS Id -- идентификатор ответственного
        FROM dbo.vwЛица_Сотрудники WHERE КодЛица=@PersonId ORDER BY КодСотрудника
        """;

    /// <summary>Исходные обычные назначения типов Natural без служебных строк.</summary>
    internal const string SELECT_NaturalTypeIds = """
        SELECT КодТипаЛица AS Id -- назначенный тип лица
        FROM dbo.Лица_ТипыЛиц WHERE КодЛица=@PersonId AND Сотрудник=0 ORDER BY КодТипаЛица
        """;

    /// <summary>Проверка уникальности псевдонима Natural. Параметры: Nickname, PersonId.</summary>
    internal const string EXISTS_NaturalNickname = """
        SELECT TOP (1) 1 AS Value -- признак другого лица с тем же псевдонимом
        FROM dbo.vwЛица WHERE Кличка=@Nickname AND КодЛица<>@PersonId
        """;

    /// <summary>Атомарно удаляет собственную версию только при наличии другой версии и доступа на запись.</summary>
    internal const string DELETE_NaturalCard = """
        DELETE FROM dbo.vwКарточкиФизЛиц
        WHERE КодКарточкиФизЛица=@CardId AND КодЛица=@PersonId
          AND dbo.fn_Лица_УровеньДоступа(КодЛица)>=2
          AND (SELECT COUNT(*) FROM dbo.vwКарточкиФизЛиц WITH (UPDLOCK,HOLDLOCK)
               WHERE КодЛица=@PersonId)>1
        """;

    /// <summary>Контекст SQL-ошибки удаления версии физлица.</summary>
    internal const string BATCH_NaturalCardDelete = "Атомарное удаление версии физлица";

    /// <summary>Доступное юрлицо вместе с полями лица, не подменяя поля выбранной версии.</summary>
    internal const string SELECT_JuridicalPerson = """
        SELECT КодЛица AS PersonId, Кличка AS Nickname, КодБизнесПроекта AS BusinessProjectId,
               КодТерритории AS TerritoryId, ГосОрганизация AS IsStateOrganization,
               БИК AS Bik, ИНН AS Inn, ОГРН AS Ogrn, ОКПО AS Okpo,
               КорСчет AS CorrespondentAccount, БИКРКЦ AS RkcBik, SWIFT AS Swift,
               Примечание AS Comment, Проверено AS Verified,
               dbo.fn_Лица_УровеньДоступа(КодЛица) AS AccessLevel,
               Изменил AS ChangedBy, Изменено AS ChangedAt
        FROM dbo.vwЛица
        WHERE КодЛица=@PersonId AND ТипЛица=1 AND dbo.fn_Лица_УровеньДоступа(КодЛица)>0
        """;

    /// <summary>Выбранная версия ЮЛ и число версий её фактического владельца.</summary>
    internal const string SELECT_JuridicalCard = """
        SELECT КодКарточкиЮрЛица AS CardId, КодЛица AS PersonId, От AS StorageFrom, До AS StorageTo,
               КодОргПравФормы AS IncorporationFormId, КраткоеНазваниеРус AS ShortNameRus,
               КраткоеНазваниеРусРП AS ShortNameRusGenitive, КраткоеНазваниеЛат AS ShortNameLat,
               ПолноеНазвание AS FullName, ОКОНХ AS Okonh, ОКВЭД AS Okved, КПП AS Kpp,
               КодЖД AS RwId, АдресЮридический AS AddressLegal, АдресЮридическийЛат AS AddressLegalLat,
               (SELECT COUNT(*) FROM dbo.vwКарточкиЮрЛиц versions
                WHERE versions.КодЛица=vwКарточкиЮрЛиц.КодЛица) AS CardCount
        FROM dbo.vwКарточкиЮрЛиц
        WHERE КодКарточкиЮрЛица=@CardId AND dbo.fn_Лица_УровеньДоступа(КодЛица)>0
        """;

    /// <summary>Атомарно удаляет собственную версию ЮЛ при доступе на запись и наличии другой версии.</summary>
    internal const string DELETE_JuridicalCard = """
        DELETE FROM dbo.vwКарточкиЮрЛиц
        WHERE КодКарточкиЮрЛица=@CardId AND КодЛица=@PersonId
          AND dbo.fn_Лица_УровеньДоступа(КодЛица)>=2
          AND (SELECT COUNT(*) FROM dbo.vwКарточкиЮрЛиц WITH (UPDLOCK,HOLDLOCK)
               WHERE КодЛица=@PersonId)>1
        """;

    /// <summary>Контекст SQL-ошибки удаления версии ЮЛ.</summary>
    internal const string BATCH_JuridicalCardDelete = "Атомарное удаление версии юрлица";

    /// <summary>InsUpd физлица; NewID читается из RETURN, SaveIssue — из результата.</summary>
    internal const string SP_PersonIndividualCardSave = "dbo.sp_Лица_InsUpd_КарточкиФизЛиц";

    /// <summary>InsUpd юрлица; NewID читается из RETURN, SaveIssue — из результата.</summary>
    internal const string SP_PersonJuridicalCardSave = "dbo.sp_Лица_InsUpd_КарточкиЮрЛиц";

    /// <summary>Контекст SQL-ошибки составной записи лица и назначений.</summary>
    internal const string BATCH_PersonCardSave = "Атомарная запись лица, карточки и назначений";

    /// <summary>Допустимые типы связи и обязательные виды обеих сторон на DS_person.</summary>
    internal const string SELECT_PersonLinkTypes = """
        SELECT КодТипаСвязиЛиц AS Id, -- фиксированный тип связи 1–4
               ТипЛицаРодителя AS ParentType, -- требуемый вид родителя
               ТипЛицаПотомка AS ChildType, -- требуемый вид потомка
               НазваниеРодителяЕЧИмП AS ParentName, -- подпись родителя
               НазваниеПотомкаЕЧИмП AS ChildName -- подпись потомка
        FROM dbo.ТипыСвязейЛиц
        ORDER BY КодТипаСвязиЛиц
        """;

    /// <summary>Поиск связей для DBSelect с направлением, типами, IDs, StartFrom и Limit+1.</summary>
    internal const string SELECT_PersonLinkLookup = """
        DECLARE @TypeIdsXmlValue xml=@TypeIdsXml;
        DECLARE @Words TABLE (Pattern nvarchar(max));
        DECLARE @Rest nvarchar(max), @End int;
        SET @Rest = LTRIM(RTRIM(Инвентаризация.dbo.fn_SplitWords(Инвентаризация.dbo.fn_ReplaceKeySymbols(@Search))));
        WHILE LEN(@Rest) > 0
        BEGIN
            SET @End = CHARINDEX(' ', @Rest + ' ');
            INSERT INTO @Words (Pattern)
                SELECT CASE WHEN @StartsWith = 1 THEN N'% ' ELSE N'%' END
                       + Инвентаризация.dbo.fn_ReplaceRusLat(LEFT(@Rest, @End - 1)) + N'%';
            SET @Rest = LTRIM(SUBSTRING(@Rest, @End + 1, LEN(@Rest)));
        END;
        WITH ranked AS (
            SELECT l.КодСвязиЛиц AS Id, l.КодТипаСвязиЛиц AS TypeId,
                   l.КодЛицаРодителя AS ParentId, l.КодЛицаПотомка AS ChildId,
                   p.Кличка AS ParentName, c.Кличка AS ChildName,
                   ROW_NUMBER() OVER (ORDER BY l.КодСвязиЛиц) AS RowNumber
            FROM dbo.vwСвязиЛиц l
            JOIN dbo.vwЛица p ON p.КодЛица=l.КодЛицаРодителя
            JOIN dbo.vwЛица c ON c.КодЛица=l.КодЛицаПотомка
            WHERE (@Id=0 OR l.КодСвязиЛиц=@Id)
              AND (@ParentId=0 OR l.КодЛицаРодителя=@ParentId)
              AND (@ChildId=0 OR l.КодЛицаПотомка=@ChildId)
              AND (NOT EXISTS (SELECT 1 FROM @TypeIdsXmlValue.nodes('/r/p') AS ids(x))
                   OR l.КодТипаСвязиЛиц IN (SELECT x.value('@id','int') FROM @TypeIdsXmlValue.nodes('/r/p') AS ids(x)))
              AND NOT EXISTS (SELECT 1 FROM @Words w
                  WHERE NOT (N' ' + ISNULL(p.КличкаRL, '') LIKE w.Pattern
                          OR N' ' + ISNULL(c.КличкаRL, '') LIKE w.Pattern))
        )
        SELECT TOP (@LimitPlusOne) Id,TypeId,ParentId,ChildId,ParentName,ChildName
        FROM ranked WHERE RowNumber>=@StartFrom ORDER BY RowNumber
        """;

    /// <summary>Контакт по ID с повторной проверкой владельца, типа связи 1, контекста стороны и доступа.</summary>
    internal const string SELECT_PersonContactLookupById = """
        DECLARE @TypeIdsXmlValue xml=@TypeIdsXml;
        SELECT TOP (1) c.КодКонтакта AS Id, c.КодЛица AS PersonId, c.КодТипаКонтакта AS TypeId,
               c.КодСвязиЛиц AS LinkId, c.Контакт AS Name
        FROM dbo.vwКонтакты c
        LEFT JOIN dbo.vwСвязиЛиц l ON l.КодСвязиЛиц=c.КодСвязиЛиц AND l.КодТипаСвязиЛиц=1
        WHERE c.КодКонтакта=@Id
          AND (c.КодЛица=@PersonId OR (l.КодСвязиЛиц IS NOT NULL
               AND ((@OwnerType=2 AND l.КодЛицаПотомка=@PersonId)
                 OR (@OwnerType=1 AND l.КодЛицаРодителя=@PersonId)
                 OR (@OwnerType=0 AND (l.КодЛицаПотомка=@PersonId OR l.КодЛицаРодителя=@PersonId)))))
          AND dbo.fn_Лица_УровеньДоступа(@PersonId)>0
          AND (@OwnerType IN (0,1,2))
          AND (NOT EXISTS (SELECT 1 FROM @TypeIdsXmlValue.nodes('/r/p') AS ids(x))
               OR c.КодТипаКонтакта IN (SELECT x.value('@id','int') FROM @TypeIdsXmlValue.nodes('/r/p') AS ids(x)))
        """;

    /// <summary>Поиск контактов владельца через legacy-процедуру.</summary>
    internal const string SP_PersonContactLookup = "dbo.sp_КонтактыЛица_Поиск";

    /// <summary>Самый длинный телефонный код и направление для нормализации номера.</summary>
    internal const string SELECT_PersonPhoneArea = """
        SELECT TOP (1) Направление AS Direction, ТелКодСтраны AS CountryCode,
               SUBSTRING(ТелефонныйКод,ISNULL(LEN(ТелКодСтраны),0)+1,LEN(ТелефонныйКод)) AS CityCode,
               ТелефонныеКоды.ДлинаКодаОбласти AS CityCodeLength, Территория AS TerritoryName
        FROM dbo.ТелефонныеКоды
        INNER JOIN dbo.Территории ON ТелефонныеКоды.КодТерритории=Территории.КодТерритории
        WHERE @Phone LIKE ТелефонныйКод+'%'
        ORDER BY LEN(ТелефонныйКод) DESC
        """;

    /// <summary>Код страны либо города для явно выбранной территории.</summary>
    internal const string SELECT_PersonPhoneCode = """
        SELECT TOP (1) CASE Территории.КодТТерритории WHEN 2 THEN ТелКодСтраны WHEN 5 THEN ТелКодСтраны
               ELSE CASE WHEN @Full=1 THEN ТелКодСтраны ELSE '' END +
                    SUBSTRING(ТелефонныйКод,ISNULL(LEN(ТелКодСтраны),0)+1,LEN(ТелефонныйКод)) END AS Value
        FROM dbo.Территории
        INNER JOIN dbo.ТелефонныеКоды ON ТелефонныеКоды.КодТерритории=Территории.КодТерритории
        WHERE Территории.КодТерритории=@AreaId
        """;

    /// <summary>Типы контактов из пересечения ID и категорий.</summary>
    internal const string SELECT_PersonContactTypes = """
        DECLARE @TypeIdsXmlValue xml=@TypeIdsXml;
        DECLARE @CategoryIdsXmlValue xml=@CategoryIdsXml;
        SELECT КодТипаКонтакта AS Id, ТипКонтакта AS Name, Категория AS Category
        FROM dbo.ТипыКонтактов
        WHERE (NOT EXISTS (SELECT 1 FROM @TypeIdsXmlValue.nodes('/r/p') AS ids(x))
               OR КодТипаКонтакта IN (SELECT x.value('@id','int') FROM @TypeIdsXmlValue.nodes('/r/p') AS ids(x)))
          AND (NOT EXISTS (SELECT 1 FROM @CategoryIdsXmlValue.nodes('/r/p') AS ids(x))
               OR Категория IN (SELECT x.value('@id','int') FROM @CategoryIdsXmlValue.nodes('/r/p') AS ids(x)))
        ORDER BY КодТипаКонтакта
        """;

    // Порог определяется видом и проверенностью фактического владельца, без sectionId из URL.
    private const string ContactSectionGranted = """
        (SELECT COUNT(*) FROM dbo.ПунктыМенюЛиц m
         WHERE m.ТипЛица=owner.ТипЛица AND m.ПунктДосье IS NOT NULL AND m.Представление='Contacts')=1
        AND EXISTS (SELECT 1 FROM dbo.ПунктыМенюЛиц m
            WHERE m.ТипЛица=owner.ТипЛица AND m.ПунктДосье IS NOT NULL AND m.Представление='Contacts'
              AND dbo.fn_Лица_УровеньДоступа(owner.КодЛица)>=
                  CASE WHEN owner.Проверено=1 THEN m.MinДоступ_Проверено ELSE m.MinДоступ_НеПроверено END)
        """;

    /// <summary>Контакт с владельцем в разрешённом контексте: прямой контакт — само лицо, связь типа 1 — сторона контекста.</summary>
    internal const string SELECT_PersonContact = """
        SELECT c.КодКонтакта AS Id, c.КодЛица AS PersonId, c.КодСвязиЛиц AS PersonLinkId,
               c.КодТипаКонтакта AS ContactTypeId, c.Контакт AS ContactText, c.КонтактRL AS ContactTextRL,
               c.КодСтраны AS CountryId, c.АдресИндекс AS Zip, c.АдресОбласть AS Region,
               c.АдресГород AS CityName, c.АдресГородRus AS CityNameRus, c.Адрес AS Address,
               c.ТелефонСтрана AS CountryPhoneCode, c.ТелефонГород AS CityPhoneCode,
               c.ТелефонНомер AS PhoneNumber, c.ТелефонДоп AS PhoneNumberAdd,
               c.ТелефонКорпНомер AS PhoneNumberCorporative, c.ДругойКонтакт AS OtherContact,
               c.Примечание AS Comment, c.Изменил AS ChangedBy, c.Изменено AS ChangedAt,
               owner.КодЛица AS OwnerPersonId,
               owner.ТипЛица AS OwnerPersonType,
               dbo.fn_Лица_УровеньДоступа(owner.КодЛица) AS AccessLevel,
               CAST(CASE WHEN
        """ + ContactSectionGranted + """
               THEN 1 ELSE 0 END AS bit) AS SectionGranted
        FROM dbo.vwКонтакты c
        LEFT JOIN dbo.vwСвязиЛиц l ON l.КодСвязиЛиц=c.КодСвязиЛиц AND l.КодТипаСвязиЛиц=1
        INNER JOIN dbo.vwЛица owner ON owner.КодЛица=CASE WHEN c.КодЛица IS NOT NULL THEN c.КодЛица
                    WHEN @ContextPersonId=0 THEN l.КодЛицаРодителя
                    WHEN @ContextPersonId=l.КодЛицаРодителя THEN l.КодЛицаРодителя
                    WHEN @ContextPersonId=l.КодЛицаПотомка THEN l.КодЛицаПотомка END
        WHERE c.КодКонтакта=@Id
          AND ((c.КодЛица IS NOT NULL AND c.КодСвязиЛиц IS NULL) OR
               (c.КодЛица IS NULL AND l.КодСвязиЛиц IS NOT NULL
                AND l.КодЛицаРодителя>0 AND l.КодЛицаПотомка>0 AND l.КодЛицаРодителя<>l.КодЛицаПотомка
                AND (@ContextPersonId<>0 OR owner.ТипЛица=1)))
          AND (@ContextPersonId=0 OR c.КодЛица=@ContextPersonId
               OR (l.КодЛицаПотомка=@ContextPersonId AND owner.ТипЛица=2)
               OR (l.КодЛицаРодителя=@ContextPersonId AND owner.ТипЛица=1))
          AND dbo.fn_Лица_УровеньДоступа(owner.КодЛица)>0
        """;

    /// <summary>Вычисление отображаемого текста контакта без изменения редактируемой модели.</summary>
    internal const string SELECT_PersonContactText = """
        SELECT dbo.fn_Лица_ФормированиеКонтакта(@ContactTypeId,@Zip,@Region,@CityName,@CityNameRus,
            @Address,@CountryId,@CountryPhoneCode,@CityPhoneCode,@PhoneNumber,@PhoneNumberAdd,@OtherContact,@ViewKind) AS Value
        """;

    /// <summary>Создание прямого контакта или контакта связи с серверной проверкой владельца.</summary>
    internal const string INSERT_PersonContact = """
        INSERT dbo.vwКонтакты (КодЛица,КодСвязиЛиц,КодТипаКонтакта,КодСтраны,
            АдресИндекс,АдресОбласть,АдресГород,АдресГородRus,Адрес,
            ТелефонСтрана,ТелефонГород,ТелефонНомер,ТелефонДоп,ДругойКонтакт,Примечание)
        SELECT @PersonId,@PersonLinkId,@ContactTypeId,@CountryId,@Zip,@Region,@CityName,@CityNameRus,@Address,
            @CountryPhoneCode,@CityPhoneCode,@PhoneNumber,@PhoneNumberAdd,@OtherContact,@Comment
        WHERE (@PersonLinkId IS NULL AND dbo.fn_Лица_УровеньДоступа(@PersonId)>=2 AND @PersonId=@ContextPersonId)
           OR (@PersonId IS NULL AND EXISTS (SELECT 1 FROM dbo.vwСвязиЛиц
               WHERE КодСвязиЛиц=@PersonLinkId AND КодТипаСвязиЛиц=1
                 AND ((@OwnerType=2 AND КодЛицаПотомка=@ContextPersonId)
                   OR (@OwnerType<>2 AND КодЛицаРодителя=@ContextPersonId))
                 AND dbo.fn_Лица_УровеньДоступа(CASE WHEN @OwnerType=2
                     THEN КодЛицаПотомка ELSE КодЛицаРодителя END)>=2));
        SELECT CONVERT(int,SCOPE_IDENTITY()) AS Value;
        """;

    /// <summary>Изменение конкретной строки с проверкой владельца, исходной даты и актуального доступа.</summary>
    internal const string UPDATE_PersonContact = """
        UPDATE c SET КодЛица=@PersonId,КодСвязиЛиц=@PersonLinkId,
            КодТипаКонтакта=@ContactTypeId,КодСтраны=@CountryId,
            АдресИндекс=@Zip,АдресОбласть=@Region,АдресГород=@CityName,АдресГородRus=@CityNameRus,Адрес=@Address,
            ТелефонСтрана=@CountryPhoneCode,ТелефонГород=@CityPhoneCode,
            ТелефонНомер=@PhoneNumber,ТелефонДоп=@PhoneNumberAdd,
            ДругойКонтакт=@OtherContact,Примечание=@Comment,Изменил=@CurrentEmployeeId,Изменено=GETUTCDATE()
        FROM dbo.vwКонтакты c
        INNER JOIN dbo.vwЛица owner ON owner.КодЛица=@ContextPersonId AND owner.ТипЛица=@OwnerType
        WHERE c.КодКонтакта=@Id
          AND ((c.КодСвязиЛиц IS NULL AND c.КодЛица=@ContextPersonId)
            OR (c.КодЛица IS NULL AND EXISTS (SELECT 1 FROM dbo.vwСвязиЛиц
                WHERE КодСвязиЛиц=c.КодСвязиЛиц AND КодТипаСвязиЛиц=1
                  AND КодЛицаРодителя>0 AND КодЛицаПотомка>0 AND КодЛицаПотомка<>КодЛицаРодителя
                  AND ((@OwnerType=2 AND КодЛицаПотомка=@ContextPersonId)
                    OR (@OwnerType=1 AND КодЛицаРодителя=@ContextPersonId)))))
          AND ((dbo.fn_Лица_УровеньДоступа(@ContextPersonId)>=2 AND
        """ + ContactSectionGranted + """
               ) OR (dbo.fn_Лица_УровеньДоступа(@ContextPersonId)>=1 AND c.Изменил=@CurrentEmployeeId))
          AND ((@OriginalChangedAt IS NULL AND c.Изменено IS NULL) OR c.Изменено=@OriginalChangedAt)
          AND ((@PersonLinkId IS NULL AND @PersonId=@ContextPersonId)
            OR (@PersonId IS NULL AND EXISTS (SELECT 1 FROM dbo.vwСвязиЛиц
                WHERE КодСвязиЛиц=@PersonLinkId AND КодТипаСвязиЛиц=1
                  AND КодЛицаРодителя>0 AND КодЛицаПотомка>0 AND КодЛицаПотомка<>КодЛицаРодителя
                  AND ((@OwnerType=2 AND КодЛицаПотомка=@ContextPersonId)
                    OR (@OwnerType=1 AND КодЛицаРодителя=@ContextPersonId)))))
        """;

    /// <summary>Удаление конкретной строки контакта с повторной проверкой владельца.</summary>
    internal const string DELETE_PersonContact = """
        DELETE c
        FROM dbo.vwКонтакты c
        INNER JOIN dbo.vwЛица owner ON owner.КодЛица=@ContextPersonId AND owner.ТипЛица=@OwnerType
        WHERE c.КодКонтакта=@Id
          AND ((c.КодСвязиЛиц IS NULL AND c.КодЛица=@ContextPersonId)
            OR (c.КодЛица IS NULL AND EXISTS (SELECT 1 FROM dbo.vwСвязиЛиц
                WHERE КодСвязиЛиц=c.КодСвязиЛиц AND КодТипаСвязиЛиц=1
                  AND КодЛицаРодителя>0 AND КодЛицаПотомка>0 AND КодЛицаПотомка<>КодЛицаРодителя
                  AND ((@OwnerType=2 AND КодЛицаПотомка=@ContextPersonId)
                    OR (@OwnerType=1 AND КодЛицаРодителя=@ContextPersonId)))))
          AND dbo.fn_Лица_УровеньДоступа(@ContextPersonId)>=2 AND
        """ + ContactSectionGranted + """
          AND ((@OriginalChangedAt IS NULL AND c.Изменено IS NULL) OR c.Изменено=@OriginalChangedAt)
        """;

    /// <summary>Контекст SQL-ошибки записи контакта.</summary>
    internal const string BATCH_PersonContactWrite = "Запись контакта лица";

    private const string PersonLinkSelect = """
        SELECT l.КодСвязиЛиц AS Id, -- код связи
               l.КодТипаСвязиЛиц AS TypeId, -- тип связи
               l.КодЛицаРодителя AS ParentId, -- код родителя
               l.КодЛицаПотомка AS ChildId, -- код потомка
               l.От AS StorageFrom, -- включительное начало
               l.До AS StorageTo, -- исключительное окончание
               l.Описание AS Description, -- описание до 300 символов
               l.Параметр AS Parameter, -- параметр места работы 0/1/2
               l.Изменил AS ChangedBy, -- сотрудник последнего изменения
               l.Изменено AS ChangedAt, -- UTC-дата последнего изменения
               p.Кличка AS ParentName, -- подпись родителя
               c.Кличка AS ChildName, -- подпись потомка
               p.ТипЛица AS ParentType, -- фактический вид родителя
               c.ТипЛица AS ChildType, -- фактический вид потомка
               t.ТипЛицаРодителя AS RequiredParentType, -- требуемый вид родителя
               t.ТипЛицаПотомка AS RequiredChildType, -- требуемый вид потомка
               t.НазваниеРодителяЕЧИмП AS ParentLabel, -- локализуемая подпись родителя
               t.НазваниеПотомкаЕЧИмП AS ChildLabel -- локализуемая подпись потомка
        """;

    private const string PersonLinkJoin = """
        JOIN dbo.vwЛица p ON p.КодЛица=l.КодЛицаРодителя
        JOIN dbo.vwЛица c ON c.КодЛица=l.КодЛицаПотомка
        JOIN dbo.ТипыСвязейЛиц t ON t.КодТипаСвязиЛиц=l.КодТипаСвязиЛиц
        """;

    /// <summary>Доступная существующая связь по серверному ID. Параметры: Id, MinLevel.</summary>
    internal const string SELECT_PersonLinkById = PersonLinkSelect + "\n" + """
        FROM dbo.vwСвязиЛиц l
        """ + "\n" + PersonLinkJoin + "\n" + """
        WHERE l.КодСвязиЛиц=@Id
          AND dbo.fn_Лица_УровеньДоступа(l.КодЛицаРодителя)>=@MinLevel
          AND dbo.fn_Лица_УровеньДоступа(l.КодЛицаПотомка)>=@MinLevel
        """;

    /// <summary>Блокируемая запись связи перед изменением или удалением. Параметры: Id, MinLevel.</summary>
    internal const string SELECT_PersonLinkWriteCurrent = PersonLinkSelect + "\n" + """
        FROM dbo.vwСвязиЛиц l WITH (UPDLOCK,HOLDLOCK)
        """ + "\n" + PersonLinkJoin + "\n" + """
        WHERE l.КодСвязиЛиц=@Id
          AND dbo.fn_Лица_УровеньДоступа(l.КодЛицаРодителя)>=@MinLevel
          AND dbo.fn_Лица_УровеньДоступа(l.КодЛицаПотомка)>=@MinLevel
        """;

    /// <summary>Фактические виды и подписи выбранных сторон. Параметры: ParentId, ChildId, MinLevel.</summary>
    internal const string SELECT_PersonLinkSides = """
        SELECT p.КодЛица AS PersonId, -- код выбранной стороны
               p.Кличка AS Name, -- подпись после возврата из выбора
               p.ТипЛица AS PersonType -- фактический вид для повторной проверки пары
        FROM dbo.vwЛица p
        WHERE p.КодЛица IN (@ParentId,@ChildId)
          AND dbo.fn_Лица_УровеньДоступа(p.КодЛица)>=@MinLevel
        """;

    /// <summary>Один тип связи перед записью. Параметр: TypeId.</summary>
    internal const string SELECT_PersonLinkType = """
        SELECT КодТипаСвязиЛиц AS Id, -- тип связи
               ТипЛицаРодителя AS ParentType, -- допустимый вид родителя
               ТипЛицаПотомка AS ChildType, -- допустимый вид потомка
               НазваниеРодителяЕЧИмП AS ParentName, -- подпись родителя
               НазваниеПотомкаЕЧИмП AS ChildName -- подпись потомка
        FROM dbo.ТипыСвязейЛиц WHERE КодТипаСвязиЛиц=@TypeId
        """;

    /// <summary>Точный существующий дубликат новой связи под блокировкой диапазона.</summary>
    internal const string SELECT_PersonLinkDuplicate = """
        SELECT TOP (1) КодСвязиЛиц AS Id -- существующий ID для идемпотентного повтора
        FROM dbo.vwСвязиЛиц WITH (UPDLOCK,HOLDLOCK)
        WHERE КодЛицаРодителя=@ParentId AND КодЛицаПотомка=@ChildId
          AND КодТипаСвязиЛиц=@TypeId AND От=@From AND До=@To
          AND Описание=@Description AND Параметр=@Parameter
        ORDER BY КодСвязиЛиц
        """;

    /// <summary>ID только что вставленной связи внутри той же транзакции.</summary>
    internal const string SELECT_PersonLinkInsertedId = """
        SELECT TOP (1) КодСвязиЛиц AS Id -- подтверждённый постоянный ключ
        FROM dbo.vwСвязиЛиц
        WHERE КодЛицаРодителя=@ParentId AND КодЛицаПотомка=@ChildId
          AND КодТипаСвязиЛиц=@TypeId AND От=@From AND До=@To
          AND Описание=@Description AND Параметр=@Parameter
        ORDER BY КодСвязиЛиц DESC
        """;

    /// <summary>Привязанные контакты запрещают удаление связи до их переназначения.</summary>
    internal const string COUNT_PersonLinkContacts = """
        SELECT COUNT(*) AS Value -- число контактов, ссылающихся на удаляемую связь
        FROM dbo.vwКонтакты WITH (UPDLOCK,HOLDLOCK)
        WHERE КодСвязиЛиц=@Id
        """;

    /// <summary>Штатная запись связи; WhatDo 0/1/2 — вставка/изменение/удаление.</summary>
    internal const string SP_PersonLinkWrite = "dbo.sp_Лица_InsUpdDel_СвязиЛиц";

    /// <summary>Контекст SQL-ошибки атомарной записи связи.</summary>
    internal const string BATCH_PersonLinkWrite = "Атомарная запись связи лиц";

    /// <summary>Разбор фразы на слова только через Инвентаризацию на DS_user.</summary>
    internal const string SELECT_PersonCaseWords = """
        SELECT Слово AS Value -- слово в именительном падеже
        FROM dbo.fn_SplitIntoWords(@Search)
        """;

    /// <summary>Падежи найденных слов через Справочники на DS_person. Параметр: Words.</summary>
    internal const string SELECT_PersonCases = """
        SELECT Код AS Id, -- код записи падежа
               Именительный AS Nominative, -- исходное слово
               Родительный AS Genitive, -- родительный падеж
               Дательный AS Dative -- дательный падеж
        FROM dbo.Падежи WHERE Именительный IN @Words
        ORDER BY Именительный
        """;

    /// <summary>Описания секций досье по виду лица. Параметр: PersonType.</summary>
    public const string SELECT_PersonDossierSections = """
        SELECT КодПунктаМенюЛиц AS Id, -- код секции
               ТипЛица AS PersonType, -- 1 — юридическое, 2 — физическое лицо
               Представление AS ViewName, -- имя представления, только известные компоненты
               КомандаРедактированияСписка AS ListEditCommand, -- команда редактора списка
               ПунктДосье AS Caption, -- заголовок секции
               MinДоступ_Проверено AS MinLevelChecked, -- минимальный уровень для проверенного лица
               MinДоступ_НеПроверено AS MinLevelNotChecked, -- минимальный уровень для непроверенного лица
               ПунктДосьеLocalizationKey AS CaptionKey, -- ключ локализации заголовка
               Рисунок AS Image, -- иконка секции
               URLФормы AS FormUrl, -- адрес формы
               URLПараметры AS UrlParameters, -- параметры формы
               ФормаРедактирования_aspx AS EditForm -- редактор секции
        FROM dbo.ПунктыМенюЛиц
        WHERE ПунктДосье IS NOT NULL AND ТипЛица = @PersonType
        """;

    /// <summary>Сотрудник и связанное лицо для входа в досье. Параметр: EmployeeId.</summary>
    public const string SELECT_PersonDossierEmployee = """
        SELECT TOP (1) КодСотрудника AS Id, -- идентификатор сотрудника
               Сотрудник AS Name, -- отображаемое имя
               КодЛица AS PersonId -- связанное лицо либо NULL
        FROM dbo.Сотрудники
        WHERE КодСотрудника = @EmployeeId
        """;

    /// <summary>Последний проход сотрудника. Параметр: EmployeeId.</summary>
    public const string SELECT_PersonInfoLastPassage = """
        SELECT Считыватель AS Reader, ПоследнийПроход AS PassedAt
        FROM dbo.ПоследнийПроходСотрудников
        WHERE КодСотрудника = @EmployeeId
        """;

    /// <summary>Контакты сотрудника для краткой подсказки. Параметры: КодСотрудника, КодТелефоннойСтанцииЗвонящего.</summary>
    public const string SP_PersonInfoEmployeeContacts = "dbo.sp_Сотрудники_Контакты";

    /// <summary>Признак логотипа лица. Параметр: PersonId.</summary>
    public const string SELECT_PersonInfoLogotypeCount = """
        SELECT COUNT(*)
        FROM dbo.ЛоготипыЛиц
        WHERE КодЛица = @PersonId
        """;

    /// <summary>Последний логотип лица. Параметр: PersonId.</summary>
    public const string SELECT_PersonInfoLogotype = """
        SELECT TOP (1) Логотип
        FROM dbo.ЛоготипыЛиц
        WHERE КодЛица = @PersonId
        ORDER BY ДатаСохранения DESC
        """;

    /// <summary>Владелец фотографии по phId до чтения содержимого. Параметр: PhotoId.</summary>
    internal const string SELECT_PersonLogotypeOwner = """
        SELECT TOP (1) КодЛица AS PersonId
        FROM dbo.ЛоготипыЛиц
        WHERE КодЛоготипаЛица = @PhotoId
        ORDER BY ДатаСохранения DESC
        """;

    /// <summary>Последний логотип с владельцем и датой. Параметры: PersonId, PhotoId.</summary>
    internal const string SELECT_PersonLogotypeEntry = """
        SELECT TOP (1) КодЛица AS PersonId, -- владелец изображения
               КодЛоготипаЛица AS PhotoId, -- идентификатор фотографии
               Логотип AS Bytes, -- содержимое изображения
               ДатаСохранения AS ChangedAt -- версия изображения
        FROM dbo.ЛоготипыЛиц
        WHERE КодЛица = @PersonId
          AND (@PhotoId IS NULL OR КодЛоготипаЛица = @PhotoId)
        ORDER BY ДатаСохранения DESC
        """;

    /// <summary>Сотрудник для сравнения с физлицом. Параметр: EmployeeId.</summary>
    internal const string SELECT_PersonEmployeeComparison = """
        SELECT КодСотрудника AS EmployeeId, -- идентификатор сотрудника
               Сотрудник AS FullName, -- полное имя для псевдонима
               Фамилия AS LastName, -- фамилия
               Имя AS FirstName, -- имя
               Отчество AS MiddleName, -- отчество
               Пол AS Gender, -- пол
               КодЛица AS PersonId -- связь с физлицом
        FROM dbo.Сотрудники
        WHERE КодСотрудника = @EmployeeId
        """;

    /// <summary>Действующая карточка физлица для сравнения. Параметр: PersonId.</summary>
    internal const string SELECT_PersonEmployeeCurrentCard = """
        SELECT TOP (1) ФамилияРус AS LastName, -- фамилия карточки
               ИмяРус AS FirstName, -- имя карточки
               ОтчествоРус AS MiddleName, -- отчество карточки
               Пол AS Gender -- пол карточки
        FROM dbo.vwКарточкиФизЛиц
        WHERE КодЛица = @PersonId AND От <= GETDATE() AND До > GETDATE()
        ORDER BY От DESC
        """;

    /// <summary>Места работы сотрудника только из Инвентаризации. Параметр: EmployeeId.</summary>
    internal const string SELECT_PersonEmployeePositions = """
        SELECT КодЛица AS OrganizationId, -- организация-работодатель
               Должность AS Position -- должность сотрудника
        FROM dbo.Должности
        WHERE КодСотрудника = @EmployeeId
        """;

    /// <summary>Названия организаций работодателей. Параметр: IdsXml.</summary>
    internal const string SELECT_PersonOrganizationNames = """
        DECLARE @IdsXmlValue xml=@IdsXml;
        SELECT КодЛица AS OrganizationId, -- идентификатор организации
               Кличка AS Organization -- название организации
        FROM dbo.vwЛица
        WHERE КодЛица IN (SELECT x.value('@id','int') FROM @IdsXmlValue.nodes('/r/p') ids(x))
        """;

    /// <summary>Текущие места работы физлица по связям типа 1. Параметр: PersonId.</summary>
    internal const string SELECT_PersonCurrentPositions = """
        SELECT l.КодЛицаРодителя AS OrganizationId, -- организация-работодатель
               p.Кличка AS Organization, -- название организации
               l.Описание AS Position -- должность
        FROM dbo.vwСвязиЛиц l
        INNER JOIN dbo.vwЛица p ON p.КодЛица=l.КодЛицаРодителя
        WHERE l.КодТипаСвязиЛиц=1 AND l.КодЛицаПотомка=@PersonId
          AND l.От<=GETDATE() AND l.До>GETDATE()
        """;

    /// <summary>Формат регистрационных номеров по территории. Параметр: TerritoryId.</summary>
    public const string SELECT_PersonRegistrationFormat = """
        SELECT КодТерритории, НазваниеОГРН, НазваниеИНН, НазваниеИНН2, НазваниеОКПО,
               ФорматОГРН, ДлинаИНН1, ДлинаИНН2, ДлинаОКПО1, ДлинаОКПО2
        FROM dbo.ФорматНомеровРегистрацииЛиц
        WHERE КодТерритории = @TerritoryId
        """;

    /// <summary>Бизнес-проекты для дополнительного фильтра. Параметры: Search, LimitPlusOne.</summary>
    public const string SELECT_PersonFilterBusinessProjects = @"
SELECT TOP (@LimitPlusOne)
       КодБизнесПроекта AS Id, -- идентификатор проекта
       БизнесПроект AS Name    -- название проекта
FROM dbo.vwБизнесПроекты
WHERE @Search = '' OR Инвентаризация.dbo.fn_ReplaceRusLat(БизнесПроект) LIKE Инвентаризация.dbo.fn_ReplaceRusLat(@Search) + '%'
ORDER BY БизнесПроект, КодБизнесПроекта";

    /// <summary>Бизнес-проект по идентификатору. Параметр: Id.</summary>
    public const string SELECT_PersonFilterBusinessProjectById = @"
SELECT КодБизнесПроекта AS Id, -- идентификатор проекта
       БизнесПроект AS Name    -- название проекта
FROM dbo.vwБизнесПроекты
WHERE КодБизнесПроекта = @Id";

    /// <summary>Страны регистрации для дополнительного фильтра. Параметры: Search, LimitPlusOne.</summary>
    public const string SELECT_PersonFilterCountries = @"
SELECT TOP (@LimitPlusOne)
       КодТерритории AS Id, -- идентификатор страны
       Территория AS Name   -- название страны
FROM dbo.Территории
WHERE КодТТерритории = 2
  AND (@Search = '' OR Территория LIKE @Search + '%' OR Caption LIKE @Search + '%')
ORDER BY Территория, КодТерритории";

    /// <summary>Страна регистрации по идентификатору. Параметр: Id.</summary>
    public const string SELECT_PersonFilterCountryById = @"
SELECT КодТерритории AS Id, -- идентификатор страны
       Территория AS Name   -- название страны
FROM dbo.Территории
WHERE КодТерритории = @Id AND КодТТерритории = 2";

    /// <summary>Темы лиц для дополнительного фильтра. Параметры: Search, LimitPlusOne.</summary>
    public const string SELECT_PersonFilterThemes = @"
SELECT TOP (@LimitPlusOne) Id, Name
FROM (
    SELECT КодТемыЛица AS Id, -- идентификатор темы
           ТемаЛица AS Name  -- название темы
    FROM dbo.vwТемыЛиц_Администрирование
    WHERE КодТемыЛица IS NOT NULL AND ТемаЛица LIKE '%' + @Search + '%'
    UNION
    SELECT КодТемыЛица, ТемаЛица
    FROM dbo.vwТемыЛиц_Tree
    WHERE КодТемыЛица NOT IN (SELECT КодТемыЛица FROM dbo.vwТемыЛиц_Администрирование WHERE КодТемыЛица IS NOT NULL)
      AND ТемаЛица LIKE '%' + @Search + '%'
) T
ORDER BY Name, Id
OPTION (MAXDOP 1)";

    /// <summary>Тема лица по идентификатору. Параметр: Id.</summary>
    public const string SELECT_PersonFilterThemeById = @"
SELECT КодТемыЛица AS Id, -- идентификатор темы
       ТемаЛица AS Name   -- название темы
FROM dbo.vwТемыЛиц
WHERE КодТемыЛица = @Id";

    /// <summary>Подписи тем по списку идентификаторов. Параметр: Ids.</summary>
    public const string SELECT_PersonFilterThemeSet = @"
SELECT КодТемыЛица AS Id, -- идентификатор темы
       ТемаЛица AS Name   -- название темы
FROM dbo.vwТемыЛиц
WHERE КодТемыЛица IN (SELECT value FROM Инвентаризация.dbo.fn_SplitInts(@Ids))
ORDER BY ТемаЛица, КодТемыЛица";

    /// <summary>Все организационно-правовые формы с сохранением вида лица.</summary>
    public const string SELECT_PersonFilterIncorporationForms = @"
SELECT КодОргПравФормы AS Id, -- идентификатор ОПФ
       ОргПравФорма AS Name,  -- название ОПФ
       ТипЛица AS PersonKind  -- вид лица: 1 — юридическое, 2 — физическое
FROM dbo.ОргПравФормы
ORDER BY ОргПравФорма, КодОргПравФормы";

    /// <summary>Лицо по идентификатору. Параметр: Id.</summary>
    public const string SELECT_ЛицоПоИдентификатору = @"
SELECT КодЛица, -- идентификатор лица
       Кличка   -- отображаемое название
FROM [Справочники].dbo.vwЛица
WHERE КодЛица = @Id";

    /// <summary>Поиск рабочих расположений. Параметры: Search, LimitPlusOne.</summary>
    public const string SELECT_РасположенияДляВыбора = @"
SELECT TOP (@LimitPlusOne)
       КодРасположения,   -- идентификатор расположения
       РасположениеPath1  -- полный путь расположения
FROM vwРасположения
WHERE РабочееМесто IN (1, 2, 3, 4, 5)
  AND Закрыто = 0
  AND (@Search = '' OR Расположение LIKE '%' + @Search + '%' OR РасположениеPath1 LIKE '%' + @Search + '%')
ORDER BY L";

    /// <summary>Расположение по идентификатору. Параметр: Id.</summary>
    public const string SELECT_РасположениеПоИдентификатору = @"
SELECT КодРасположения,  -- идентификатор расположения
       РасположениеPath1 -- полный путь расположения
FROM vwРасположения
WHERE КодРасположения = @Id";

    /// <summary>Поиск документов. Параметры: Search, PersonId, LimitPlusOne.</summary>
    public const string SELECT_ДокументыДляВыбора = @"
SELECT TOP (@LimitPlusOne)
       T0.КодДокумента,      -- идентификатор документа
       T0.НазваниеДокумента, -- название документа
       T0.НомерДокумента,    -- номер документа
       T0.ДатаДокумента      -- дата документа
FROM vwДокументы T0
WHERE (@Search = '' OR T0.НазваниеДокумента LIKE '%' + @Search + '%' OR T0.НомерДокумента LIKE '%' + @Search + '%')
  AND (@PersonId IS NULL OR EXISTS (SELECT 1 FROM dbo.vwЛицаДокументов P WHERE P.КодДокумента = T0.КодДокумента AND P.КодЛица = @PersonId))
  AND (@DocumentTypeId IS NULL OR T0.КодТипаДокумента = @DocumentTypeId)
ORDER BY T0.ДатаДокумента DESC, T0.КодДокумента DESC";

    /// <summary>Документ по идентификатору. Параметр: Id.</summary>
    public const string SELECT_ДокументПоИдентификатору = @"
SELECT КодДокумента,      -- идентификатор документа
       НазваниеДокумента, -- название документа
       НомерДокумента,    -- номер документа
       ДатаДокумента      -- дата документа
FROM vwДокументы
WHERE КодДокумента = @Id";

    /// <summary>Акты списания, содержащие оборудование. Параметр: EquipmentId.</summary>
    public const string SELECT_АктыСписанияОборудования = @"
SELECT D.КодДокумента,      -- идентификатор акта
       D.НазваниеДокумента, -- название акта
       D.НомерДокумента,    -- номер акта
       D.ДатаДокумента      -- дата акта
FROM vwПозицииАктовСписанияОборудования X
INNER JOIN vwДокументы D ON D.КодДокумента = X.КодДокумента
WHERE X.КодОборудования = @EquipmentId
ORDER BY D.КодДокумента DESC";

    /// <summary>Уникальные лица документа, кроме владельца. Параметры: DocumentId, OwnerId.</summary>
    public const string SELECT_ПоставщикиДокумента = @"
SELECT DISTINCT КодЛица -- идентификатор лица документа
FROM dbo.vwЛицаДокументов
WHERE КодДокумента = @DocumentId
  AND КодЛица <> @OwnerId";

    /// <summary>Поиск телефонных пулов. Параметры: Search, LimitPlusOne.</summary>
    public const string SELECT_ПулыТелефоновДляВыбора = @"
SELECT TOP (@LimitPlusOne)
       КодПулаТелефонов, -- идентификатор пула
       ПулТелефона       -- отображаемое название
FROM vwПулыТелефонов
WHERE @Search = '' OR ПулТелефона LIKE '%' + @Search + '%'
ORDER BY ПулТелефона";

    /// <summary>Телефонный пул по идентификатору. Параметр: Id.</summary>
    public const string SELECT_ПулТелефоновПоИдентификатору = @"
SELECT КодПулаТелефонов, -- идентификатор пула
       ПулТелефона       -- отображаемое название
FROM vwПулыТелефонов
WHERE КодПулаТелефонов = @Id";

    /// <summary>Телефонные номера оборудования. Параметр: EquipmentId.</summary>
    public const string SELECT_ТелефонныеНомераОборудования = @"
SELECT КодТелефонногоНомера,       -- идентификатор номера
       @EquipmentId AS КодОборудования, -- оборудование текущей формы
       Описание,                   -- отображаемое описание
       Основной,                   -- основной номер
       КодОборудованияПодключения, -- оборудование подключения
       НомерАвтонабора,            -- номер автонабора
       ЗадержкаАвтонабора,         -- задержка автонабора
       СрокВозврата,               -- срок возврата
       Примечание,                 -- примечание к сроку
       Изменил,                    -- изменивший сотрудник
       Изменено                    -- время изменения
FROM dbo.fn_НомераТелАппаратов(@EquipmentId)
ORDER BY Основной DESC, Описание";

    /// <summary>Актуальные привязки номера ко всем карточкам оборудования. Параметр: PhoneId.</summary>
    public const string SELECT_ТелефонныйНомерАктуальныеПривязки = @"
SELECT КодОборудования -- фактическая карточка оборудования
FROM ТелефонныеНомераОборудование
WHERE КодТелефонногоНомера = @PhoneId";

    /// <summary>Количество номеров на текущем расположении оборудования в гостиничном номере. Параметр: EquipmentId.</summary>
    public const string SELECT_UniquePhoneNumberInHotel = @"
SELECT COUNT(*) AS N -- количество телефонных номеров
FROM ТелефонныеНомераОборудование P
INNER JOIN ОборудованиеРасположение R ON P.КодОборудования = R.КодОборудования
INNER JOIN vwРасположения L ON R.КодРасположения = L.КодРасположения
WHERE P.КодОборудования = @EquipmentId
  AND L.РабочееМесто = 2
  AND NOT EXISTS (SELECT 1 FROM ОборудованиеРасположение X
                  WHERE X.КодОборудования = R.КодОборудования AND X.От > R.От)";

    private const string GUARD_ИсходнаяТелефоннаяСвязь_Проверка = @"
IF NOT EXISTS (SELECT 1 FROM ТелефонныеНомераОборудование WITH (UPDLOCK, HOLDLOCK)
               WHERE КодТелефонногоНомера = {0} AND КодОборудования = @КодОборудования
                 AND (КодОборудованияПодключения = {1} OR (КодОборудованияПодключения IS NULL AND {1} IS NULL))
                 AND ISNULL(НомерАвтонабора, '') = {2}
                 AND (ЗадержкаАвтонабора = {3} OR (ЗадержкаАвтонабора IS NULL AND {3} IS NULL))
                 AND Основной = {4}
                 AND (СрокВозврата = {5} OR (СрокВозврата IS NULL AND {5} IS NULL))
                 AND ISNULL(Примечание, '') = {6})";

    /// <summary>Проверка фактических исходных значений связи внутри транзакции.</summary>
    public const string GUARD_ИсходнаяТелефоннаяСвязь = GUARD_ИсходнаяТелефоннаяСвязь_Проверка + @"
    RAISERROR('Исходная телефонная связь была изменена или удалена. Обновите данные и повторите операцию.', 16, 1);";

    private const string RETURN_КонфликтТелефоннойСвязи = @"
    BEGIN SELECT -1; RETURN; END; -- Исходная связь больше не совпадает";

    /// <summary>Возвращает конфликт связи, оставляя откат вызывающей транзакции.</summary>
    public const string GUARD_ИсходнаяТелефоннаяСвязьEnlisted =
        GUARD_ИсходнаяТелефоннаяСвязь_Проверка + RETURN_КонфликтТелефоннойСвязи;

    private const string DELETE_ОборудованиеТелефона_Строка = @"
DELETE FROM ТелефонныеНомераОборудование
WHERE КодТелефонногоНомера = {0} AND КодОборудования = @КодОборудования;
IF @@ROWCOUNT <> 1";

    /// <summary>Удаление подтверждённой связи номера с оборудованием. Формат: параметр номера.</summary>
    public const string DELETE_ОборудованиеТелефона = DELETE_ОборудованиеТелефона_Строка + @"
    RAISERROR('Исходная телефонная связь не найдена. Изменения отменены.', 16, 1);";

    /// <summary>Удаляет одну связь внутри вызывающей транзакции и возвращает конфликт при несовпадении.</summary>
    public const string DELETE_ОборудованиеТелефонаEnlisted =
        DELETE_ОборудованиеТелефона_Строка + RETURN_КонфликтТелефоннойСвязи;

    private const string UPDATE_ОборудованиеТелефонаСвязи_Строка = @"
UPDATE ТелефонныеНомераОборудование
SET КодОборудованияПодключения = {1},
    НомерАвтонабора = {2},
    ЗадержкаАвтонабора = {3},
    Основной = {4},
    СрокВозврата = {5},
    Примечание = {6}
WHERE КодТелефонногоНомера = {0} AND КодОборудования = @КодОборудования
  AND (КодОборудованияПодключения = {7} OR (КодОборудованияПодключения IS NULL AND {7} IS NULL))
  AND ISNULL(НомерАвтонабора, '') = {8}
  AND (ЗадержкаАвтонабора = {9} OR (ЗадержкаАвтонабора IS NULL AND {9} IS NULL))
  AND Основной = {10}
  AND (СрокВозврата = {11} OR (СрокВозврата IS NULL AND {11} IS NULL))
  AND ISNULL(Примечание, '') = {12};
IF @@ROWCOUNT <> 1";

    /// <summary>Обновление связи и CAS по фактическим исходным значениям.</summary>
    public const string UPDATE_ОборудованиеТелефонаСвязи = UPDATE_ОборудованиеТелефонаСвязи_Строка + @"
    RAISERROR('Исходная телефонная связь была изменена или удалена. Изменения отменены.', 16, 1);";

    /// <summary>Обновляет связь внутри вызывающей транзакции и возвращает конфликт при несовпадении.</summary>
    public const string UPDATE_ОборудованиеТелефонаСвязиEnlisted =
        UPDATE_ОборудованиеТелефонаСвязи_Строка + RETURN_КонфликтТелефоннойСвязи;

    /// <summary>Обновление срока возврата связи. Формат: параметры номера, срока и примечания.</summary>
    public const string UPDATE_ОборудованиеТелефонаСрокВозврата = @"
UPDATE ТелефонныеНомераОборудование
SET СрокВозврата = {1}, Примечание = {2}
WHERE КодТелефонногоНомера = {0} AND КодОборудования = @КодОборудования";

    /// <summary>Добавление связи номера с оборудованием. Формат: параметры номера, оборудования подключения, срока и примечания.</summary>
    public const string INSERT_ОборудованиеТелефона = @"
INSERT INTO ТелефонныеНомераОборудование
    (КодТелефонногоНомера, КодОборудования, КодОборудованияПодключения, СрокВозврата, Примечание)
VALUES ({0}, @КодОборудования, {1}, {2}, {3})";

    /// <summary>Общий источник допустимых номеров телефона оборудования.</summary>
    public const string PhoneNumberCandidateSource = "dbo.fn_НомераДляТелАппаратов(@LocationId, @EmployeeId, @EquipmentTypeId, @PhoneIdBase, @EquipmentId)";

    /// <summary>Полная проекция FinderTel с ограничением видимости по рабочему представлению номеров.</summary>
    public const string SELECT_FinderTel = """
        SELECT F.КодТелефонногоНомера AS Id,          -- ключ выбора номера
               F.ТелефонныйНомер AS ShortNumber,     -- короткий номер
               F.ПолныйНомер AS FullNumber,          -- полный номер
               F.КодТипаТелефонныхНомеров AS PhoneTypeId, -- тип номера
               F.Абонент AS Subscriber,             -- подпись абонента из функции допуска
               T0.КодСотрудника AS SubscriberEmployeeId, -- адресат карточки сотрудника
               F.КодОборудованияПодключения AS ConnectionEquipmentId, -- подпись оборудования подключения
               L.КодРасположения AS ConnectionLocationId -- адресат карточки расположения
        FROM
        """ + " " + PhoneNumberCandidateSource + """
         F
        JOIN dbo.vwТелефонныеНомераИзменение T0 ON T0.КодТелефонногоНомера=F.КодТелефонногоНомера
        OUTER APPLY (
            SELECT TOP (1) R.КодРасположения -- последнее расположение оборудования подключения
            FROM dbo.ОборудованиеРасположение R
            WHERE R.КодОборудования=F.КодОборудованияПодключения
            ORDER BY R.От DESC
        ) L
        WHERE 1=1
        """;

    /// <summary>Один проход справочника иконок и имён типов номеров.</summary>
    public const string SELECT_FinderTelTypes = """
        SELECT КодТипаТелефонныхНомеров AS Id,ТипТелефонныхНомеров AS Name,icon AS Icon
        FROM dbo.ТипыТелефонныхНомеров;
        """;

    /// <summary>Размер и страница списка выбора с серверной сортировкой.</summary>
    public const string SELECT_FinderPage = """
        SELECT COUNT(*) FROM ({0}) filtered;
        SELECT ranked.* FROM (SELECT filtered.*, ROW_NUMBER() OVER (ORDER BY {1}) AS __row FROM ({0}) filtered) ranked
        WHERE ranked.__row BETWEEN @FirstRow AND @LastRow ORDER BY ranked.__row;
        """;

    /// <summary>Уникальные значения колонки без собственной фильтрации.</summary>
    public const string SELECT_FinderDistinct = """
        SELECT TOP (@Limit) v FROM (SELECT DISTINCT {1} AS v FROM ({0}) filtered) valueset ORDER BY v;
        """;

    /// <summary>Поиск телефонных номеров. Параметры legacy-функции, Search, LimitPlusOne и исключённые ID.</summary>
    public const string SELECT_ТелефонныеНомераДляВыбора = @"
SELECT TOP (@LimitPlusOne)
       T0.КодТелефонногоНомера, -- идентификатор номера
       ISNULL(T0.ПолныйНомер + CASE WHEN T0.ПолныйНомер <> T0.ТелефонныйНомер
             THEN '[' + T0.ТелефонныйНомер + ']' ELSE '' END + ' '
             + ISNULL(E.ФИО + ISNULL(' (' + NULLIF(T0.Подключено, '') + ')', ''), T0.Подключено),
             '#' + CONVERT(varchar, T0.КодТелефонногоНомера)) AS Телефон, -- отображаемое имя
       T0.КодТелефоннойСтанции, -- идентификатор АТС
       ISNULL(S.XorcomName, '') AS XorcomName -- признак Xorcom
FROM " + PhoneNumberCandidateSource + @" F
INNER JOIN vwТелефонныеНомераИзменение T0 ON T0.КодТелефонногоНомера = F.КодТелефонногоНомера
LEFT JOIN Сотрудники E ON E.КодСотрудника = T0.КодСотрудника
LEFT JOIN ТелефонныеСтанции S ON S.КодТелефоннойСтанции = T0.КодТелефоннойСтанции
WHERE (@Search = '' OR T0.ТелефонныйНомер LIKE '%' + @Search + '%'
       OR T0.ПолныйНомер LIKE '%' + @Search + '%' OR T0.Подключено LIKE '%' + @Search + '%'
       OR E.ФИО LIKE '%' + @Search + '%')
ORDER BY Телефон";

    /// <summary>Телефонный номер по идентификатору. Параметр: Id.</summary>
    public const string SELECT_ТелефонныйНомерПоИдентификатору = @"
SELECT T0.КодТелефонногоНомера, -- идентификатор номера
       ISNULL(T0.ПолныйНомер + CASE WHEN T0.ПолныйНомер <> T0.ТелефонныйНомер
             THEN '[' + T0.ТелефонныйНомер + ']' ELSE '' END + ' '
             + ISNULL(E.ФИО + ISNULL(' (' + NULLIF(T0.Подключено, '') + ')', ''), T0.Подключено),
             '#' + CONVERT(varchar, T0.КодТелефонногоНомера)) AS Телефон, -- отображаемое имя
       T0.КодТелефоннойСтанции, -- идентификатор АТС
       ISNULL(S.XorcomName, '') AS XorcomName -- признак Xorcom
FROM vwТелефонныеНомераИзменение T0
LEFT JOIN Сотрудники E ON E.КодСотрудника = T0.КодСотрудника
LEFT JOIN ТелефонныеСтанции S ON S.КодТелефоннойСтанции = T0.КодТелефоннойСтанции
WHERE T0.КодТелефонногоНомера = @Id";

    /// <summary>Оборудование подключения аналогового номера сотрудника на расположении. Параметры: PhoneId, EmployeeId, LocationId.</summary>
    public const string SELECT_ТелефонныйНомерОборудованиеПодключения = @"
SELECT КодОборудованияПодключения -- оборудование, доступное для подключения аналогового номера
FROM (
    SELECT DISTINCT P.КодТелефонногоНомера, P.ТелефонныйНомер,
           E.КодОборудования AS КодОборудованияПодключения
    FROM ТелефонныеНомераОборудование L
    INNER JOIN vwТелефонныеНомераИзменение P ON L.КодТелефонногоНомера = P.КодТелефонногоНомера
    LEFT JOIN Сотрудники EMP ON P.КодСотрудника = EMP.КодСотрудника
    INNER JOIN vwОборудование E ON L.КодОборудования = E.КодОборудования
    INNER JOIN МоделиОборудования M ON E.КодМоделиОборудования = M.КодМоделиОборудования
    INNER JOIN ОборудованиеРасположение R ON E.КодОборудования = R.КодОборудования
    INNER JOIN vwРасположения LOC ON R.КодРасположения = LOC.КодРасположения
    INNER JOIN vwРасположения OFFICE ON LOC.L >= OFFICE.L AND LOC.R <= OFFICE.R
    INNER JOIN vwРасположения TARGET ON OFFICE.L <= TARGET.L AND OFFICE.R >= TARGET.R
    WHERE P.КодТипаТелефонныхНомеров = 200 AND M.КодТипаОборудования = 29
      AND (P.КодСотрудника = @EmployeeId OR @EmployeeId IS NULL)
      AND R.От = (SELECT MAX(X.От) FROM ОборудованиеРасположение X WHERE X.КодОборудования = E.КодОборудования)
      AND TARGET.КодРасположения = @LocationId AND (OFFICE.Офис = 1 OR OFFICE.Parent IS NULL)
      AND NOT EXISTS (SELECT 1 FROM ТелефонныеНомераОборудование X
                      WHERE X.КодТелефонногоНомера = L.КодТелефонногоНомера
                        AND X.КодОборудованияПодключения = E.КодОборудования)
) X
WHERE КодТелефонногоНомера = @PhoneId";

    /// <summary>Проверка наличия параметра процедуры. Параметры: ProcedureName, ParameterName.</summary>
    public const string SELECT_ПроцедураИмеетПараметр = @"
SELECT COUNT(*) -- количество совпавших параметров
FROM sys.parameters
WHERE object_id = OBJECT_ID(@ProcedureName) AND name = @ParameterName";

    /// <summary>Синхронизация номера с Xorcom.</summary>
    public const string SP_PhoneSync_Xorcom = "dbo.sp_Xorcom_PhoneNumberSync";

    /// <summary>Синхронизация оборудования с Cisco Call Manager.</summary>
    public const string SP_PhoneSync_Ccm = "dbo.sp_CCM_PhoneSync";

    /// <summary>История сетевых имён оборудования. Параметр: EquipmentId.</summary>
    public const string SELECT_ОборудованиеСетевыеИмена = @"
SELECT N.КодОборудования, -- оборудование
       N.СетевоеИмя,       -- сетевое имя
       N.Изменено,         -- время изменения UTC
       N.Изменил,          -- идентификатор изменившего
       E.ФИО AS ИзменилФИО -- ФИО изменившего
FROM vwОборудованиеСетевыеИмена N
LEFT JOIN Сотрудники E ON E.КодСотрудника = N.Изменил
WHERE N.КодОборудования = @EquipmentId
ORDER BY N.Изменено DESC";

    /// <summary>Другое оборудование той же legacy-группы на рабочем месте. Параметры: Id, IT, EquipmentId.</summary>
    public const string SELECT_ПредупреждениеОборудованиеНаРабочемМесте = @"
SELECT E.КодОборудования AS EquipmentId, -- другое оборудование на рабочем месте
       E.МодельОборудования AS ModelName, -- модель для текста предупреждения
       E.СетевоеИмя AS NetworkName -- сетевое имя для текста предупреждения
FROM vwОборудованиеСписок E
INNER JOIN vwОборудованиеСписок CurrentEquipment
  ON CurrentEquipment.КодОборудования = @EquipmentId
WHERE E.КодРасположения = @Id
  AND (@IT = 0 OR @IT = 1 AND E.КодТипаОборудования < 100)
  AND E.Списано IS NULL
  AND E.КодОборудования <> @EquipmentId
  AND E.РабочееМесто = 1
  -- Подтверждённые группы LocationEquipment_form: компьютеры, мониторы и телефоны; отдельного GroupId нет.
  AND ((CurrentEquipment.КодТипаОборудования IN (1, 3, 5) AND E.КодТипаОборудования IN (1, 3, 5))
    OR (CurrentEquipment.КодТипаОборудования IN (6, 7) AND E.КодТипаОборудования IN (6, 7))
    OR (CurrentEquipment.КодТипаОборудования IN (20, 21, 30) AND E.КодТипаОборудования IN (20, 21, 30)))
ORDER BY E.МодельОборудования";

    /// <summary>История расположений оборудования. Параметр: EquipmentId.</summary>
    public const string SELECT_ОборудованиеРасположение = @"
SELECT R.КодОборудования, -- оборудование
       R.От,              -- начало периода UTC
       R.КодРасположения, -- расположение
       L.РасположениеPath1, -- путь расположения
       R.СрокВозврата,    -- срок возврата
       R.Примечания,      -- примечания
       R.Изменил,         -- идентификатор изменившего
       E.ФИО AS ИзменилФИО, -- ФИО изменившего
       R.Изменено         -- время изменения UTC
FROM ОборудованиеРасположение R
LEFT JOIN vwРасположения L ON L.КодРасположения = R.КодРасположения
LEFT JOIN Сотрудники E ON E.КодСотрудника = R.Изменил
WHERE R.КодОборудования = @EquipmentId
ORDER BY R.От";

    /// <summary>Признак действующего ответственного. Параметр: EquipmentId.</summary>
    public const string SELECT_ОборудованиеЕстьТекущийОтветственный = @"
SELECT COUNT(*) -- количество действующих ответственных
FROM ОборудованиеСотрудников
WHERE КодОборудования = @EquipmentId AND До IS NULL";

    /// <summary>Добавление расположения и связанных SIM телефонной станции.</summary>
    public const string INSERT_ОборудованиеРасположение = @"
IF NOT EXISTS (SELECT 1 FROM ОборудованиеРасположение WHERE КодОборудования = @КодОборудования AND От > @От)
    INSERT ОборудованиеРасположение (КодОборудования, От, КодРасположения, СрокВозврата, Примечания)
    VALUES (@КодОборудования, @От, @КодРасположения, @СрокВозврата, @Примечания);
ELSE
    RAISERROR('За время пока Вы выбирали расположение оборудования кто-то уже добавил новое расположение этому оборудованию.', 12, 1);

DECLARE @СетевоеИмя varchar(50) = '';
SET @СетевоеИмя = ISNULL((
    SELECT E.СетевоеИмя
    FROM vwОборудование E
    WHERE E.КодОборудования = @КодОборудования AND E.СетевоеИмя <> '' AND E.Списано IS NULL
      AND EXISTS (SELECT 1 FROM МоделиОборудования M
                  WHERE M.КодМоделиОборудования = E.КодМоделиОборудования
                    AND M.КодТипаОборудования = 28)), '');
IF @СетевоеИмя <> ''
BEGIN
    ;WITH SimКартыВТелефоннойСтанции AS (
        SELECT R.КодОборудования, R.КодРасположения, R.СрокВозврата, R.Примечания
        FROM ОборудованиеРасположение R
        INNER JOIN vwОборудование E ON R.КодОборудования = E.КодОборудования
        INNER JOIN МоделиОборудования M ON E.КодМоделиОборудования = M.КодМоделиОборудования
        WHERE E.Списано IS NULL AND M.КодТипаОборудования = 27
          AND R.Примечания LIKE (@СетевоеИмя + '%')
          AND NOT EXISTS (SELECT 1 FROM ОборудованиеРасположение X
                          WHERE X.КодОборудования = R.КодОборудования AND X.От > R.От)
    )
    INSERT ОборудованиеРасположение (КодОборудования, От, КодРасположения, СрокВозврата, Примечания)
    SELECT S.КодОборудования, @От, @КодРасположения, S.СрокВозврата, S.Примечания
    FROM SimКартыВТелефоннойСтанции S
    WHERE S.КодРасположения <> @КодРасположения;
END";

    /// <summary>Выбирает действительные области SIM для перемещения оборудования.</summary>
    internal const string SELECT_ОборудованиеРасположениеПереносSim = @"

DECLARE @СетевоеИмя varchar(50) = '';
SET @СетевоеИмя = ISNULL((
    SELECT E.СетевоеИмя
    FROM vwОборудование E
    WHERE E.КодОборудования = @КодОборудования AND E.СетевоеИмя <> '' AND E.Списано IS NULL
      AND EXISTS (SELECT 1 FROM МоделиОборудования M
                  WHERE M.КодМоделиОборудования = E.КодМоделиОборудования
                    AND M.КодТипаОборудования = 28)), '');

SELECT R.КодОборудования AS EquipmentId, COUNT_BIG(*) AS SourceRowCount
FROM ОборудованиеРасположение R
INNER JOIN vwОборудование E ON R.КодОборудования = E.КодОборудования
INNER JOIN МоделиОборудования M ON E.КодМоделиОборудования = M.КодМоделиОборудования
WHERE @СетевоеИмя <> ''
  AND NOT EXISTS (SELECT 1 FROM ОборудованиеРасположение P
                  WHERE P.КодОборудования = @КодОборудования AND P.От > @От)
  AND E.Списано IS NULL AND M.КодТипаОборудования = 27
  AND R.Примечания LIKE (@СетевоеИмя + '%')
  AND NOT EXISTS (SELECT 1 FROM ОборудованиеРасположение X
                  WHERE X.КодОборудования = R.КодОборудования AND X.От > R.От)
  AND R.КодРасположения <> @КодРасположения
GROUP BY R.КодОборудования
ORDER BY R.КодОборудования;
";

    /// <summary>Записывает исходное расположение и ожидаемую группу SIM в транзакции вызывающей стороны.</summary>
    internal const string INSERT_ОборудованиеРасположениеEnlisted = @"

DECLARE @LocationFrom datetime = @От;
IF @КодОборудования <= 0 OR EXISTS (
    SELECT 1 FROM ОборудованиеРасположение WITH (UPDLOCK, HOLDLOCK)
    WHERE КодОборудования = @КодОборудования AND От >= @От
)
BEGIN
    SELECT 10 AS Status, 0 AS ConfirmedEquipmentId;
    RETURN;
END;

INSERT ОборудованиеРасположение (КодОборудования, От, КодРасположения, СрокВозврата, Примечания)
VALUES (@КодОборудования, @От, @КодРасположения, @СрокВозврата, @Примечания);

IF @@ROWCOUNT <> 1
BEGIN
    SELECT 12 AS Status, 0 AS ConfirmedEquipmentId;
    RETURN;
END;

DECLARE @LocationStationName varchar(50) = '';
SET @LocationStationName = ISNULL((
    SELECT E.СетевоеИмя
    FROM vwОборудование E
    WHERE E.КодОборудования = @КодОборудования AND E.СетевоеИмя <> '' AND E.Списано IS NULL
      AND EXISTS (SELECT 1 FROM МоделиОборудования M
                  WHERE M.КодМоделиОборудования = E.КодМоделиОборудования
                    AND M.КодТипаОборудования = 28)), '');

DECLARE @LocationSimRows TABLE (
    EquipmentId int NOT NULL,
    ReturnDate datetime NULL,
    Notes nvarchar(max) NULL
);

INSERT @LocationSimRows (EquipmentId, ReturnDate, Notes)
SELECT R.КодОборудования, R.СрокВозврата, R.Примечания
FROM ОборудованиеРасположение R WITH (UPDLOCK, HOLDLOCK)
INNER JOIN vwОборудование E ON R.КодОборудования = E.КодОборудования
INNER JOIN МоделиОборудования M ON E.КодМоделиОборудования = M.КодМоделиОборудования
WHERE @LocationStationName <> ''
  AND E.Списано IS NULL AND M.КодТипаОборудования = 27
  AND R.Примечания LIKE (@LocationStationName + '%')
  AND NOT EXISTS (SELECT 1 FROM ОборудованиеРасположение X WITH (UPDLOCK, HOLDLOCK)
                  WHERE X.КодОборудования = R.КодОборудования AND X.От > R.От)
  AND R.КодРасположения <> @КодРасположения;

IF EXISTS (SELECT EquipmentId FROM @LocationSimRows GROUP BY EquipmentId HAVING COUNT(*) <> 1)
   OR EXISTS (SELECT EquipmentId FROM @LocationSimRows EXCEPT SELECT EquipmentId FROM @ExpectedSim)
   OR EXISTS (SELECT EquipmentId FROM @ExpectedSim EXCEPT SELECT EquipmentId FROM @LocationSimRows)
   OR EXISTS (
       SELECT 1 FROM @LocationSimRows S
       JOIN ОборудованиеРасположение P WITH (UPDLOCK, HOLDLOCK)
         ON P.КодОборудования = S.EquipmentId AND P.От = @От
   )
BEGIN
    SELECT 11 AS Status, 0 AS ConfirmedEquipmentId;
    RETURN;
END;

DECLARE @LocationSimCount int = (SELECT COUNT(*) FROM @LocationSimRows);
IF @LocationSimCount > 0
BEGIN
    INSERT ОборудованиеРасположение (КодОборудования, От, КодРасположения, СрокВозврата, Примечания)
    SELECT EquipmentId, @От, @КодРасположения, ReturnDate, Notes
    FROM @LocationSimRows;

    IF @@ROWCOUNT <> @LocationSimCount
    BEGIN
        SELECT 12 AS Status, 0 AS ConfirmedEquipmentId;
        RETURN;
    END;
END;

INSERT @LocationSimRows (EquipmentId, ReturnDate, Notes)
VALUES (@КодОборудования, @СрокВозврата, @Примечания);
";

    /// <summary>Проверяет сохранённые расположения после завершения всех связанных записей.</summary>
    internal const string CHECK_ОборудованиеРасположениеEnlisted = @"

IF EXISTS (
    SELECT 1
    FROM @LocationSimRows S
    WHERE (SELECT COUNT(*) FROM ОборудованиеРасположение P WITH (UPDLOCK, HOLDLOCK)
           WHERE P.КодОборудования = S.EquipmentId AND P.От = @LocationFrom) <> 1
       OR NOT EXISTS (
           SELECT 1
           FROM ОборудованиеРасположение P WITH (UPDLOCK, HOLDLOCK)
           WHERE P.КодОборудования = S.EquipmentId
             AND P.От = @LocationFrom
             AND P.КодРасположения = @КодРасположения
             AND EXISTS (
                 SELECT P.СрокВозврата, CONVERT(varbinary(max), ISNULL(CONVERT(nvarchar(max), P.Примечания), N'')), DATALENGTH(ISNULL(CONVERT(nvarchar(max), P.Примечания), N''))
                 INTERSECT
                 SELECT S.ReturnDate, CONVERT(varbinary(max), ISNULL(S.Notes, N'')), DATALENGTH(ISNULL(S.Notes, N''))
             )
       )
)
BEGIN
    SELECT 12 AS Status, 0 AS ConfirmedEquipmentId;
    RETURN;
END;
";

    /// <summary>Обновление срока возврата и примечаний расположения с исходной версией строки.</summary>
    public const string UPDATE_ОборудованиеРасположение = @"
SET XACT_ABORT ON;
BEGIN TRANSACTION;
UPDATE ОборудованиеРасположение
SET СрокВозврата = @СрокВозврата, Примечания = @Примечания
WHERE КодОборудования = @КодОборудования
  AND От = @От
  AND Изменено = @ИсходноеИзменено;
IF @@ROWCOUNT <> 1
BEGIN
    ROLLBACK TRANSACTION;
    RAISERROR('Период расположения был изменён или удалён другим пользователем.', 16, 1);
    RETURN;
END;
COMMIT TRANSACTION;";

    /// <summary>Добавление ответственного сотрудника.</summary>
    public const string INSERT_ОборудованиеСотрудников = @"
INSERT ОборудованиеСотрудников (КодОборудования, От, КодСотрудника, СрокВозврата, Примечания)
VALUES (@КодОборудования, @От, @КодСотрудника, @СрокВозврата, @Примечания)";

    /// <summary>История ответственных сотрудников. Параметр: EquipmentId.</summary>
    public const string SELECT_ОборудованиеСотрудники = @"
SELECT R.КодОборудования, -- оборудование
       R.От,              -- начало периода UTC
       R.До,              -- окончание периода UTC
       R.КодСотрудника,   -- ответственный сотрудник
       E.Сотрудник,       -- ФИО сотрудника
       R.СрокВозврата,    -- срок возврата
       R.Примечания,      -- примечания
       R.Изменил,         -- идентификатор изменившего
       CH.ФИО AS ИзменилФИО, -- ФИО изменившего
       R.Изменено         -- время изменения UTC
FROM ОборудованиеСотрудников R
LEFT JOIN Сотрудники E ON E.КодСотрудника = R.КодСотрудника
LEFT JOIN Сотрудники CH ON CH.КодСотрудника = R.Изменил
WHERE R.КодОборудования = @EquipmentId
ORDER BY R.От";

    /// <summary>Добавление ответственного при перемещении оборудования «На руках».</summary>
    public const string INSERT_ОборудованиеСотрудникаИзРасположения = @"
INSERT ОборудованиеСотрудников (КодОборудования, От, КодСотрудника, СрокВозврата, Примечания)
VALUES (@КодОборудования, @От, @КодСотрудника, NULL, N'')";

    /// <summary>Закрытие только ожидаемого открытого периода ответственности.</summary>
    public const string UPDATE_ОборудованиеСотрудников_Закрытие = @"
UPDATE ОборудованиеСотрудников
SET До = @До
WHERE КодОборудования = @КодОборудования
  AND От = @ТекущийОт
  AND КодСотрудника = @ТекущийКодСотрудника
  AND Изменено = @ТекущееИзменено
  AND До IS NULL";

    /// <summary>Обновление срока возврата и примечаний с исходной версией ответственного.</summary>
    public const string UPDATE_ОборудованиеСотрудников = @"
SET XACT_ABORT ON;
BEGIN TRANSACTION;
UPDATE ОборудованиеСотрудников
SET СрокВозврата = @СрокВозврата, Примечания = @Примечания
WHERE КодОборудования = @КодОборудования
  AND От = @От
  AND Изменено = @ИсходноеИзменено;
IF @@ROWCOUNT <> 1
BEGIN
    ROLLBACK TRANSACTION;
    RAISERROR('Период ответственности был изменён или удалён другим пользователем.', 16, 1);
    RETURN;
END;
COMMIT TRANSACTION;";

    internal const string UPDATE_ОборудованиеРасположениеEnlisted = @"
-- При ненулевом статусе вызывающая сторона откатывает транзакцию.
DECLARE @Status int = 0;
DECLARE @ConfirmedEquipmentId int = 0;

UPDATE ОборудованиеРасположение
SET СрокВозврата = @СрокВозврата, Примечания = @Примечания
WHERE КодОборудования = @КодОборудования
  AND От = @От
  AND КодРасположения = @КодРасположения
  AND Изменено = @ИсходноеИзменено
  AND NOT EXISTS (SELECT 1 FROM ОборудованиеРасположение WITH (UPDLOCK, HOLDLOCK)
                  WHERE КодОборудования = @КодОборудования AND От > @От);

IF @@ROWCOUNT <> 1 SET @Status = 1;

IF @Status = 0
BEGIN
    SELECT @ConfirmedEquipmentId = period.КодОборудования
    FROM ОборудованиеРасположение AS period WITH (UPDLOCK, HOLDLOCK)
    WHERE period.КодОборудования = @КодОборудования
      AND period.КодОборудования > 0
      AND period.КодРасположения = @КодРасположения
      AND period.От = @От
      AND (SELECT COUNT(*) FROM ОборудованиеРасположение WITH (UPDLOCK, HOLDLOCK)
           WHERE КодОборудования = @КодОборудования AND От = @От) = 1
      AND EXISTS (
          SELECT period.СрокВозврата,
                 CONVERT(varbinary(max), ISNULL(CONVERT(nvarchar(max), period.Примечания), N'')), DATALENGTH(ISNULL(CONVERT(nvarchar(max), period.Примечания), N''))
          INTERSECT
          SELECT @СрокВозврата,
                 CONVERT(varbinary(max), CONVERT(nvarchar(max), @Примечания)), DATALENGTH(CONVERT(nvarchar(max), @Примечания))
      );

    IF @ConfirmedEquipmentId = 0 SET @Status = 3;
END;

SELECT @Status AS Status, @ConfirmedEquipmentId AS ConfirmedEquipmentId;";

    internal const string UPDATE_ОборудованиеСотрудниковEnlisted = @"
-- При ненулевом статусе вызывающая сторона откатывает транзакцию.
DECLARE @Status int = 0;
DECLARE @ConfirmedEquipmentId int = 0;

UPDATE ОборудованиеСотрудников
SET СрокВозврата = @СрокВозврата, Примечания = @Примечания
WHERE КодОборудования = @КодОборудования
  AND От = @От
  AND КодСотрудника = @КодСотрудника
  AND Изменено = @ИсходноеИзменено
  AND ((До IS NULL AND @ИсходноеДо IS NULL) OR До = @ИсходноеДо)
  AND NOT EXISTS (SELECT 1 FROM ОборудованиеСотрудников WITH (UPDLOCK, HOLDLOCK)
                  WHERE КодОборудования = @КодОборудования AND От > @От);

IF @@ROWCOUNT <> 1 SET @Status = 1;

IF @Status = 0
BEGIN
    SELECT @ConfirmedEquipmentId = period.КодОборудования
    FROM ОборудованиеСотрудников AS period WITH (UPDLOCK, HOLDLOCK)
    WHERE period.КодОборудования = @КодОборудования
      AND period.КодОборудования > 0
      AND period.КодСотрудника = @КодСотрудника
      AND period.От = @От
      AND ((period.До IS NULL AND @ИсходноеДо IS NULL) OR period.До = @ИсходноеДо)
      AND (SELECT COUNT(*) FROM ОборудованиеСотрудников WITH (UPDLOCK, HOLDLOCK)
           WHERE КодОборудования = @КодОборудования AND От = @От) = 1
      AND EXISTS (
          SELECT period.СрокВозврата,
                 CONVERT(varbinary(max), ISNULL(CONVERT(nvarchar(max), period.Примечания), N'')), DATALENGTH(ISNULL(CONVERT(nvarchar(max), period.Примечания), N''))
          INTERSECT
          SELECT @СрокВозврата,
                 CONVERT(varbinary(max), CONVERT(nvarchar(max), @Примечания)), DATALENGTH(CONVERT(nvarchar(max), @Примечания))
      );

    IF @ConfirmedEquipmentId = 0 SET @Status = 3;
END;

SELECT @Status AS Status, @ConfirmedEquipmentId AS ConfirmedEquipmentId;";

    internal const string INSERT_ОборудованиеСотрудниковEnlisted = @"
-- При ненулевом статусе вызывающая сторона откатывает транзакцию.
DECLARE @Status int = 0;
DECLARE @ConfirmedEquipmentId int = 0;

IF EXISTS (
    SELECT 1 FROM ОборудованиеСотрудников WITH (UPDLOCK, HOLDLOCK)
    WHERE КодОборудования = @КодОборудования
      AND От = @От
)
    SET @Status = 2;
ELSE
BEGIN
    INSERT ОборудованиеСотрудников (КодОборудования, От, КодСотрудника, СрокВозврата, Примечания)
    VALUES (@КодОборудования, @От, @КодСотрудника, @СрокВозврата, @Примечания);

    IF @@ROWCOUNT <> 1 SET @Status = 3;
END;

IF @Status = 0
BEGIN
    SELECT @ConfirmedEquipmentId = period.КодОборудования
    FROM ОборудованиеСотрудников AS period WITH (UPDLOCK, HOLDLOCK)
    WHERE period.КодОборудования = @КодОборудования
      AND period.КодОборудования > 0
      AND period.От = @От
      AND period.КодСотрудника = @КодСотрудника
      AND (SELECT COUNT(*) FROM ОборудованиеСотрудников WITH (UPDLOCK, HOLDLOCK)
           WHERE КодОборудования = @КодОборудования AND От = @От) = 1
      AND EXISTS (
          SELECT period.СрокВозврата,
                 CONVERT(varbinary(max), ISNULL(CONVERT(nvarchar(max), period.Примечания), N'')), DATALENGTH(ISNULL(CONVERT(nvarchar(max), period.Примечания), N''))
          INTERSECT
          SELECT @СрокВозврата,
                 CONVERT(varbinary(max), CONVERT(nvarchar(max), @Примечания)), DATALENGTH(CONVERT(nvarchar(max), @Примечания))
      );

    IF @ConfirmedEquipmentId = 0 SET @Status = 3;
END;

SELECT @Status AS Status, @ConfirmedEquipmentId AS ConfirmedEquipmentId;";

    /// <summary>Учётные записи оборудования без паролей. Параметр: EquipmentId.</summary>
    public const string SELECT_ОборудованиеУчётныеЗаписи = @"
SELECT КодОборудования,   -- оборудование
       Логин,             -- логин
       ОграниченныеПрава, -- признак ограниченных прав
       Примечание         -- примечание
FROM vwОборудованиеУчётныеЗаписи
WHERE КодОборудования = @EquipmentId
ORDER BY Логин";

    /// <summary>Пароль одной учётной записи. Параметры: EquipmentId, Login.</summary>
    public const string SELECT_ОборудованиеУчётнаяЗаписьПароль = @"
SELECT Пароль -- секрет, возвращаемый только отдельным запросом
FROM vwОборудованиеУчётныеЗаписи
WHERE КодОборудования = @EquipmentId
  AND Логин = @Login";

    /// <summary>Защищённый снимок полной строки учётной записи с фиксированной серверной опцией блокировки.</summary>
    public const string SELECT_ОборудованиеУчётнаяЗаписьСнимок = @"
SELECT КодОборудования,   -- оборудование
       Логин,             -- логин
       Пароль,            -- пароль из отдельного авторизованного чтения
       ОграниченныеПрава, -- признак ограниченных прав
       Примечание         -- примечание
FROM ОборудованиеУчётныеЗаписи {0}
WHERE КодОборудования = @EquipmentId AND Логин = @Login";

    /// <summary>Добавление учётной записи оборудования.</summary>
    public const string INSERT_ОборудованиеУчётныеЗаписи = @"
INSERT ОборудованиеУчётныеЗаписи (КодОборудования, Логин, Пароль, ОграниченныеПрава, Примечание)
VALUES (@КодОборудования, @Логин, @Пароль, @ОграниченныеПрава, @Примечание)";

    internal const string INSERT_ОборудованиеУчётныеЗаписиEnlisted = INSERT_ОборудованиеУчётныеЗаписи + ";\nSELECT @@ROWCOUNT;";

    /// <summary>Обновление учётной записи по составному ключу.</summary>
    public const string UPDATE_ОборудованиеУчётныеЗаписи = @"
UPDATE ОборудованиеУчётныеЗаписи
SET Пароль = @Пароль,             -- новый пароль
    ОграниченныеПрава = @ОграниченныеПрава, -- признак ограниченных прав
    Примечание = @Примечание      -- примечание
WHERE КодОборудования = @КодОборудования
  AND Логин = @Логин;
SELECT @@ROWCOUNT";

    /// <summary>Удаление учётной записи по составному ключу.</summary>
    public const string DELETE_ОборудованиеУчётныеЗаписи = @"
DELETE ОборудованиеУчётныеЗаписи
WHERE КодОборудования = @КодОборудования
  AND Логин = @Логин;
SELECT @@ROWCOUNT";

    /// <summary>Фактический тип и признаки дочерних секций сохранённого оборудования. Параметр: EquipmentId.</summary>
    public const string SELECT_ОборудованиеТипДляДочернихЗаписей = @"
SELECT T.КодТипаОборудования, -- фактический тип модели
       T.ЕстьMACадрес, -- максимальное количество MAC-адресов
       T.ЕстьХарактеристикиКомпьютера, -- признак характеристик компьютера
       T.ЕстьХарактеристикиSIM -- признак характеристик SIM
FROM vwОборудование E
INNER JOIN МоделиОборудования M ON E.КодМоделиОборудования = M.КодМоделиОборудования
INNER JOIN ТипыОборудования T ON M.КодТипаОборудования = T.КодТипаОборудования
WHERE E.КодОборудования = @EquipmentId";

    /// <summary>Фактические тип, модель и число банков памяти сохранённого компьютера. Параметр: EquipmentId.</summary>
    public const string SELECT_КомпьютерКонтекстСохранения = @"
SELECT E.КодМоделиОборудования AS ModelId, -- фактическая модель оборудования
       T.КодТипаОборудования AS EquipmentTypeId, -- фактический тип модели
       T.ЕстьХарактеристикиКомпьютера AS HasComputerCharacteristics, -- признак компьютера
       CONVERT(int, M.БанковПамяти) AS MemoryBanks -- число банков памяти модели
FROM vwОборудование E
INNER JOIN МоделиОборудования M ON E.КодМоделиОборудования = M.КодМоделиОборудования
INNER JOIN ТипыОборудования T ON M.КодТипаОборудования = T.КодТипаОборудования
WHERE E.КодОборудования = @EquipmentId";

    /// <summary>История конфигурации компьютера. Параметр: EquipmentId.</summary>
    public const string SELECT_Компьютеры_КодОборудования = @"
SELECT C.КодОборудования, -- оборудование
       C.С, -- дата снимка
       C.RAM, -- общий объём RAM, Мб
       C.RAMDetail, -- компоненты RAM
       C.HD, -- общий объём HD, Гб
       C.HDDetail, -- компоненты HD
       C.SSD, -- общий объём SSD, Гб
       C.SSDDetail, -- компоненты SSD
       C.КодСтандартнойКонфигурации1, -- первая конфигурация
       C.ДатаСтандартнойКонфигурации1, -- дата первой конфигурации
       C.КодСтандартнойКонфигурации2, -- вторая конфигурация
       C.ДатаСтандартнойКонфигурации2, -- дата второй конфигурации
       C.Лицензия, -- лицензия
       C.Примечания, -- примечания
       C.Изменил, -- изменивший сотрудник
       CH.ФИО AS ИзменилФИО, -- ФИО изменившего
       C.Изменено, -- время изменения
       C1.СтандартнаяКонфигурация AS Конфигурация1, -- название первой конфигурации
       C2.СтандартнаяКонфигурация AS Конфигурация2 -- название второй конфигурации
FROM Компьютеры C
LEFT JOIN Сотрудники CH ON CH.КодСотрудника = C.Изменил
LEFT JOIN СтандартныеКонфигурации C1 ON C1.КодСтандартнойКонфигурации = C.КодСтандартнойКонфигурации1
LEFT JOIN СтандартныеКонфигурации C2 ON C2.КодСтандартнойКонфигурации = C.КодСтандартнойКонфигурации2
WHERE C.КодОборудования = @EquipmentId
ORDER BY C.С";

    /// <summary>Справочник стандартных конфигураций.</summary>
    public const string SELECT_СтандартныеКонфигурации = @"
SELECT КодСтандартнойКонфигурации, -- идентификатор
       СтандартнаяКонфигурация -- название
FROM СтандартныеКонфигурации
ORDER BY СтандартнаяКонфигурация";

    /// <summary>Добавление нового или обновление исходного дневного снимка компьютера.</summary>
    public const string UPDATE_Компьютеры = @"
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRY
    BEGIN TRANSACTION;
    IF @ОжидаетсяСуществующий = 1
    BEGIN
        UPDATE Компьютеры
        SET RAM = @RAM, -- общий объём RAM, Мб
            RAMDetail = @RAMDetail, -- компоненты RAM
            HD = @HD, -- общий объём HD, Гб
            HDDetail = @HDDetail, -- компоненты HD
            SSD = @SSD, -- общий объём SSD, Гб
            SSDDetail = @SSDDetail, -- компоненты SSD
            КодСтандартнойКонфигурации1 = @КодСтандартнойКонфигурации1, -- первая конфигурация
            ДатаСтандартнойКонфигурации1 = @ДатаСтандартнойКонфигурации1, -- дата первой конфигурации
            КодСтандартнойКонфигурации2 = @КодСтандартнойКонфигурации2, -- вторая конфигурация
            ДатаСтандартнойКонфигурации2 = @ДатаСтандартнойКонфигурации2, -- дата второй конфигурации
            Лицензия = @Лицензия, -- лицензия
            Примечания = @Примечания -- примечания
        WHERE КодОборудования = @КодОборудования
          AND С = @С
          AND Изменено = @ИсходноеИзменено;
        IF @@ROWCOUNT <> 1
            RAISERROR('Конфигурация компьютера была изменена или удалена другим пользователем.', 16, 1);
    END
    ELSE
    BEGIN
        IF EXISTS (SELECT 1 FROM Компьютеры WITH (UPDLOCK, HOLDLOCK)
                   WHERE КодОборудования = @КодОборудования AND С = @С)
            RAISERROR('Конфигурация компьютера за этот день уже добавлена другим пользователем.', 16, 1);
        INSERT Компьютеры (
            КодОборудования, -- оборудование
            С, -- дата снимка
            RAM, -- общий объём RAM, Мб
            RAMDetail, -- компоненты RAM
            HD, -- общий объём HD, Гб
            HDDetail, -- компоненты HD
            SSD, -- общий объём SSD, Гб
            SSDDetail, -- компоненты SSD
            КодСтандартнойКонфигурации1, -- первая конфигурация
            ДатаСтандартнойКонфигурации1, -- дата первой конфигурации
            КодСтандартнойКонфигурации2, -- вторая конфигурация
            ДатаСтандартнойКонфигурации2, -- дата второй конфигурации
            Лицензия, -- лицензия
            Примечания -- примечания
        )
        VALUES (@КодОборудования, @С, @RAM, @RAMDetail, @HD, @HDDetail, @SSD, @SSDDetail,
                @КодСтандартнойКонфигурации1, @ДатаСтандартнойКонфигурации1,
                @КодСтандартнойКонфигурации2, @ДатаСтандартнойКонфигурации2, @Лицензия, @Примечания);
    END;
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    DECLARE @ErrorMessage nvarchar(4000) = ERROR_MESSAGE();
    DECLARE @ErrorSeverity int = ERROR_SEVERITY();
    DECLARE @ErrorState int = ERROR_STATE();
    RAISERROR(@ErrorMessage, @ErrorSeverity, @ErrorState);
END CATCH;";

    /// <summary>Подтверждает сохранение точного дневного снимка в транзакции вызывающей стороны.</summary>
    internal const string UPDATE_КомпьютерыEnlisted = @"
SET NOCOUNT ON;
DECLARE @Status int = 0;
DECLARE @ConfirmedEquipmentId int = 0;

-- Вызывающая сторона откатывает транзакцию при ненулевом статусе.
-- Статус 1 означает конфликт версии, 2 означает занятую дату, 3 означает результат без подтверждения.
IF @ОжидаетсяСуществующий = 1
BEGIN
    UPDATE Компьютеры
    SET RAM = @RAM,
        RAMDetail = @RAMDetail,
        HD = @HD,
        HDDetail = @HDDetail,
        SSD = @SSD,
        SSDDetail = @SSDDetail,
        КодСтандартнойКонфигурации1 = @КодСтандартнойКонфигурации1,
        ДатаСтандартнойКонфигурации1 = @ДатаСтандартнойКонфигурации1,
        КодСтандартнойКонфигурации2 = @КодСтандартнойКонфигурации2,
        ДатаСтандартнойКонфигурации2 = @ДатаСтандартнойКонфигурации2,
        Лицензия = @Лицензия,
        Примечания = @Примечания
    WHERE КодОборудования = @КодОборудования
      AND С = @С
      AND Изменено = @ИсходноеИзменено;

    IF @@ROWCOUNT <> 1 SET @Status = 1;
END
ELSE IF EXISTS (SELECT 1 FROM Компьютеры WITH (UPDLOCK, HOLDLOCK)
                WHERE КодОборудования = @КодОборудования AND С = @С)
    SET @Status = 2;
ELSE
BEGIN
    INSERT Компьютеры (КодОборудования, С, RAM, RAMDetail, HD, HDDetail, SSD, SSDDetail,
                      КодСтандартнойКонфигурации1, ДатаСтандартнойКонфигурации1,
                      КодСтандартнойКонфигурации2, ДатаСтандартнойКонфигурации2,
                      Лицензия, Примечания)
    VALUES (@КодОборудования, @С, @RAM, @RAMDetail, @HD, @HDDetail, @SSD, @SSDDetail,
            @КодСтандартнойКонфигурации1, @ДатаСтандартнойКонфигурации1,
            @КодСтандартнойКонфигурации2, @ДатаСтандартнойКонфигурации2,
            @Лицензия, @Примечания);

    IF @@ROWCOUNT <> 1 SET @Status = 3;
END;

IF @Status = 0
BEGIN
    IF (SELECT COUNT(*) FROM Компьютеры WITH (UPDLOCK, HOLDLOCK)
        WHERE КодОборудования = @КодОборудования AND С = @С) = 1
    BEGIN
        SELECT @ConfirmedEquipmentId = snapshot.КодОборудования
        FROM Компьютеры AS snapshot WITH (UPDLOCK, HOLDLOCK)
        WHERE snapshot.КодОборудования = @КодОборудования
          AND snapshot.КодОборудования > 0
          AND snapshot.С = @С
          AND EXISTS (
              SELECT snapshot.RAM, CONVERT(varbinary(max), ISNULL(CONVERT(nvarchar(max), snapshot.RAMDetail), N'')), DATALENGTH(ISNULL(CONVERT(nvarchar(max), snapshot.RAMDetail), N'')),
                     snapshot.HD, CONVERT(varbinary(max), ISNULL(CONVERT(nvarchar(max), snapshot.HDDetail), N'')), DATALENGTH(ISNULL(CONVERT(nvarchar(max), snapshot.HDDetail), N'')),
                     snapshot.SSD, CONVERT(varbinary(max), ISNULL(CONVERT(nvarchar(max), snapshot.SSDDetail), N'')), DATALENGTH(ISNULL(CONVERT(nvarchar(max), snapshot.SSDDetail), N'')),
                     snapshot.КодСтандартнойКонфигурации1, snapshot.ДатаСтандартнойКонфигурации1,
                     snapshot.КодСтандартнойКонфигурации2, snapshot.ДатаСтандартнойКонфигурации2,
                     CONVERT(varbinary(max), ISNULL(CONVERT(nvarchar(max), snapshot.Лицензия), N'')), DATALENGTH(ISNULL(CONVERT(nvarchar(max), snapshot.Лицензия), N'')),
                     CONVERT(varbinary(max), ISNULL(CONVERT(nvarchar(max), snapshot.Примечания), N'')), DATALENGTH(ISNULL(CONVERT(nvarchar(max), snapshot.Примечания), N''))
              INTERSECT
              SELECT @RAM, CONVERT(varbinary(max), ISNULL(CONVERT(nvarchar(max), @RAMDetail), N'')), DATALENGTH(ISNULL(CONVERT(nvarchar(max), @RAMDetail), N'')),
                     @HD, CONVERT(varbinary(max), ISNULL(CONVERT(nvarchar(max), @HDDetail), N'')), DATALENGTH(ISNULL(CONVERT(nvarchar(max), @HDDetail), N'')),
                     @SSD, CONVERT(varbinary(max), ISNULL(CONVERT(nvarchar(max), @SSDDetail), N'')), DATALENGTH(ISNULL(CONVERT(nvarchar(max), @SSDDetail), N'')),
                     @КодСтандартнойКонфигурации1, @ДатаСтандартнойКонфигурации1,
                     @КодСтандартнойКонфигурации2, @ДатаСтандартнойКонфигурации2,
                     CONVERT(varbinary(max), ISNULL(CONVERT(nvarchar(max), @Лицензия), N'')), DATALENGTH(ISNULL(CONVERT(nvarchar(max), @Лицензия), N'')),
                     CONVERT(varbinary(max), ISNULL(CONVERT(nvarchar(max), @Примечания), N'')), DATALENGTH(ISNULL(CONVERT(nvarchar(max), @Примечания), N''))
          );
    END;

    IF @ConfirmedEquipmentId = 0 SET @Status = 3;
END;

SELECT @Status AS Status, @ConfirmedEquipmentId AS ConfirmedEquipmentId;";

    /// <summary>Сведения SIM без PIN/PUK. Параметр: EquipmentId.</summary>
    public const string SELECT_SIMКарты_КодОборудования = @"
SELECT S.КодОборудования, -- оборудование
       S.НомерТелефона, -- номер телефона
       S.От, -- активация UTC
       S.КодДоговора, -- договор связи
       D.КодЛицаИсполнителя, -- лицо исполнителя
       ISNULL(D.Исполнитель + ' - ' + D.Заказчик + ISNULL(' №' + NULLIF(D.НомерДокумента, ''), ''), '') AS Договор, -- договор
       S.КодЛицаПерсональныхДанных, -- лицо ПДн
       COALESCE(E.Сотрудник, C.Кличка) AS ЛицоПерсональныхДанных, -- название лица ПДн
       S.Изменил, -- изменивший сотрудник
       ISNULL(CH.ФИО, '') AS ИзменилФИО, -- ФИО изменившего
       S.Изменено -- время изменения
FROM vwSIMКарты S
LEFT JOIN ДоговорыСвязи D ON S.КодДоговора = D.КодДокумента
LEFT JOIN ЛицаЗаказчики C ON S.КодЛицаПерсональныхДанных = C.КодЛица
LEFT JOIN Сотрудники E ON S.КодЛицаПерсональныхДанных = E.КодЛица
LEFT JOIN Сотрудники CH ON S.Изменил = CH.КодСотрудника
WHERE S.КодОборудования = @EquipmentId";

    /// <summary>Данные SIM и договора для доступной текущему пользователю детализации. Параметр: EquipmentId.</summary>
    public const string SELECT_SIMКарта_Детализация = @"
SELECT S.КодОборудования, -- оборудование
       S.НомерТелефона, -- номер телефона
       S.КодДоговора, -- идентификатор договора
       D.КодЛицаИсполнителя, -- актуальный оператор договора
       ISNULL(D.Исполнитель + ' - ' + D.Заказчик + ISNULL(' №' + NULLIF(D.НомерДокумента, ''), ''), '') AS Договор, -- договор
       ISNULL(U.ОкруглениеСуммы, 2) AS ОкруглениеСуммы, -- округление суммы
       ISNULL(U.СтавкаНДС, 1) AS СтавкаНДС, -- ставка НДС
       U.НДСВТарификации, -- НДС включён в тарификацию
       U.НДСНаСумму, -- НДС начисляется на общую сумму
       CONVERT(tinyint, CASE WHEN EXISTS (SELECT 1 FROM fn_ТекущиеРоли()
                                          WHERE КодРоли IN (41, 42) AND КодЛица IN (0, D.КодЛицаЗаказчика))
                             THEN 1 ELSE 0 END) AS Подчинённый -- доступ по роли без внешней БД тарификации
FROM vwSIMКарты S
LEFT JOIN ДоговорыСвязи D ON S.КодДоговора = D.КодДокумента
LEFT JOIN УсловияДоговоровСвязи U ON S.КодДоговора = U.КодДоговора
WHERE S.КодОборудования = @EquipmentId";

    /// <summary>Признак наличия внешней БД тарификации на текущем SQL Server.</summary>
    public const string SELECT_SIMДетализация_ЕстьТарификация = @"
SELECT CASE WHEN DB_ID(N'Тарификация') IS NULL THEN 0 ELSE 1 END; -- внешняя БД доступна в текущем стенде";

    /// <summary>Проверка детализации по подчинённым сотрудникам во внешней БД. Параметр: ContractId.</summary>
    public const string SELECT_SIMДетализация_Подчинённый = @"
SELECT CASE WHEN EXISTS (SELECT 1 FROM Тарификация.dbo.vwТарификацияСотовыхИтоги T
                         INNER JOIN dbo.fn_Подчинённые() P ON T.КодСотрудника = P.КодСотрудника
                         WHERE T.КодДоговора = @ContractId)
            THEN 1 ELSE 0 END; -- доступ по подчинённым сотрудникам";

    /// <summary>SIM по идентификатору без секретов. Параметр: EquipmentId.</summary>
    public const string SELECT_SIMКарта_Одна = @"
SELECT S.КодОборудования, -- оборудование
       S.НомерТелефона, -- номер телефона
       S.От, -- активация UTC
       S.КодДоговора, -- договор связи
       S.КодЛицаПерсональныхДанных, -- лицо ПДн
       D.КодЛицаИсполнителя -- лицо исполнителя
FROM vwSIMКарты S
LEFT JOIN ДоговорыСвязи D ON S.КодДоговора = D.КодДокумента
WHERE S.КодОборудования = @EquipmentId";

    /// <summary>Секретные коды одной SIM. Параметр: EquipmentId.</summary>
    public const string SELECT_SIMКарта_Секреты = @"
SELECT PIN, -- PIN
       PIN2, -- PIN2
       PUK, -- PUK
       PUK2 -- PUK2
FROM vwSIMКарты
WHERE КодОборудования = @EquipmentId";

    private const string ACTIVE_SIM_Дубликаты = @"
FROM vwSIMКарты S
WHERE S.НомерТелефона = @PhoneNumber
  AND S.КодОборудования <> @EquipmentId
  AND EXISTS (SELECT 1 FROM vwОборудование E
              WHERE E.КодОборудования = S.КодОборудования AND E.Списано IS NULL)";

    /// <summary>Другая активная SIM с тем же номером. Параметры: EquipmentId, PhoneNumber.</summary>
    public const string SELECT_SimКарты_Другая_С_Тем_Же_Номером = "SELECT TOP 1 S.КодОборудования -- оборудование дубликата" + ACTIVE_SIM_Дубликаты;

    /// <summary>Проверяет точный набор активных дубликатов под блокировкой транзакции записи.</summary>
    internal const string SELECT_АктивныеДубликатыSIM = "SELECT S.КодОборудования -- оборудование дубликата" + ACTIVE_SIM_Дубликаты;

    /// <summary>Полный снимок одной SIM для отдельного чтения с проверенным правом на коды.</summary>
    public const string SELECT_SIMКарта_СнимокРедактора = @"
SELECT КодОборудования AS EquipmentId, -- ключ SIM
       НомерТелефона AS PhoneNumber, -- номер телефона
       От AS ActivatedAtUtc, -- исходная активация UTC
       КодДоговора AS ContractId, -- договор
       КодЛицаПерсональныхДанных AS PersonalDataPersonId, -- лицо ПДн
       Изменил AS ChangedById, -- изменивший сотрудник
       Изменено AS ChangedAt, -- время последнего изменения
       PIN AS Pin, PIN2 AS Pin2, -- коды доступа
       PUK AS Puk, PUK2 AS Puk2 -- коды разблокировки
FROM vwSIMКарты
WHERE КодОборудования = @EquipmentId";

    /// <summary>Проверка ожидаемого отсутствия SIM в транзакции добавления.</summary>
    public const string SELECT_SIMКарты_ОжидаетсяОтсутствие = @"
IF EXISTS (SELECT 1 FROM vwSIMКарты WITH (UPDLOCK, HOLDLOCK) WHERE КодОборудования = @КодОборудования)";

    /// <summary>Обновление существующей SIM с исходным состоянием в WHERE.</summary>
    public const string UPDATE_SIMКарты = @"
UPDATE vwSIMКарты
SET НомерТелефона = @НомерТелефона, -- номер телефона
    От = @От, -- активация UTC
    КодДоговора = @КодДоговора, -- договор
    КодЛицаПерсональныхДанных = @КодЛицаПерсональныхДанных, -- лицо ПДн
    PIN = @PIN, -- PIN
    PIN2 = @PIN2, -- PIN2
    PUK = @PUK, -- PUK
    PUK2 = @PUK2 -- PUK2
WHERE КодОборудования = @КодОборудования";

    /// <summary>Создание новой SIM после проверки отсутствия строки.</summary>
    public const string INSERT_SIMКарты = @"
INSERT vwSIMКарты (
    КодОборудования, -- оборудование
    НомерТелефона, -- номер телефона
    От, -- активация UTC
    КодДоговора, -- договор
    КодЛицаПерсональныхДанных, -- лицо ПДн
    PIN, -- PIN
    PIN2, -- PIN2
    PUK, -- PUK
    PUK2 -- PUK2
)
VALUES (@КодОборудования, @НомерТелефона, @От, @КодДоговора, @КодЛицаПерсональныхДанных,
        @PIN, @PIN2, @PUK, @PUK2);";

    /// <summary>Удаление только сведений SIM с исходным состоянием в WHERE.</summary>
    public const string DELETE_ID_SIMКарты = @"
DELETE vwSIMКарты
WHERE КодОборудования = @EquipmentId";

    /// <summary>Проверка точных исходных полей SIM в операторе изменения или удаления.</summary>
    public const string WHERE_SIMКарты_ИсходноеСостояние = @"
  AND CONVERT(varbinary(100), CONVERT(nvarchar(50), НомерТелефона)) = CONVERT(varbinary(100), @ИсходныйНомер)
  AND От = @ИсходноеОт
  AND (КодДоговора = @ИсходныйДоговор OR (КодДоговора IS NULL AND @ИсходныйДоговор IS NULL))
  AND (КодЛицаПерсональныхДанных = @ИсходноеЛицоПДн OR (КодЛицаПерсональныхДанных IS NULL AND @ИсходноеЛицоПДн IS NULL))
  AND Изменил = @ИсходныйИзменил
  AND Изменено = @ИсходноеИзменено
  AND CONVERT(varbinary(8), CONVERT(nvarchar(4), PIN)) = CONVERT(varbinary(8), @ИсходныйPIN)
  AND CONVERT(varbinary(16), CONVERT(nvarchar(8), PIN2)) = CONVERT(varbinary(16), @ИсходныйPIN2)
  AND CONVERT(varbinary(16), CONVERT(nvarchar(8), PUK)) = CONVERT(varbinary(16), @ИсходныйPUK)
  AND CONVERT(varbinary(16), CONVERT(nvarchar(8), PUK2)) = CONVERT(varbinary(16), @ИсходныйPUK2);";

    /// <summary>Незавершённые договоры мобильной связи. {0} — сервер из DS_resource. Параметры: Search, LimitPlusOne.</summary>
    public const string SELECT_ДоговорыМобильнойСвязи = @"
SELECT TOP (@LimitPlusOne)
       КодДокумента, -- идентификатор договора
       Исполнитель + ' - ' + Заказчик + ISNULL(' №' + NULLIF(НомерДокумента, ''), '') AS ДоговорНазвание, -- название
       КодЛицаЗаказчика, -- заказчик
       COALESCE((SELECT P.ТипЛица FROM {0}.[Справочники].dbo.vwЛица P WHERE P.КодЛица = ДоговорыСвязи.КодЛицаЗаказчика), 1) AS ТипЛицаЗаказчика -- фактический тип лица заказчика
FROM ДоговорыСвязи
WHERE Сотовая = 1
  AND РаботаЗавершена = 0
  AND (@Search = '' OR Исполнитель LIKE '%' + @Search + '%' OR Заказчик LIKE '%' + @Search + '%'
       OR НомерДокумента LIKE '%' + @Search + '%')
ORDER BY Исполнитель, Заказчик, НомерДокумента";

    /// <summary>Договор мобильной связи по идентификатору. {0} — сервер из DS_resource. Параметр: Id.</summary>
    public const string SELECT_ДоговорМобильнойСвязиПоИдентификатору = @"
SELECT КодДокумента, -- идентификатор договора
       Исполнитель + ' - ' + Заказчик + ISNULL(' №' + NULLIF(НомерДокумента, ''), '') AS ДоговорНазвание, -- название
       КодЛицаЗаказчика, -- заказчик
       COALESCE((SELECT P.ТипЛица FROM {0}.[Справочники].dbo.vwЛица P WHERE P.КодЛица = ДоговорыСвязи.КодЛицаЗаказчика), 1) AS ТипЛицаЗаказчика -- фактический тип лица заказчика
FROM ДоговорыСвязи
WHERE Сотовая = 1
  AND КодДокумента = @Id";

    /// <summary>Лица ПДн по договору, оборудованию и техническим тарифам.</summary>
    public const string SELECT_ЛицаПерсональныхДанных = @"
;WITH ТарифныеПланы(КодТипаДопУслугиСотОператора) AS (
    SELECT word FROM dbo.fn_SplitText(@TechnicalTariffs)
),
Договора(КодДоговора, КодЛицаЗаказчика, Заказчик) AS (
    SELECT КодДокумента, КодЛицаЗаказчика, Заказчик
    FROM ДоговорыСвязи
    WHERE (@ContractId IS NULL OR КодДокумента = @ContractId)
      AND КодЛицаЗаказчика IS NOT NULL
),
SIMКартыДопУслуги(НомерТелефона) AS (
    SELECT U.НомерТелефона
    FROM vwSIMКартыДопУслугиСотОператора U
    WHERE EXISTS (SELECT 1 FROM ТарифныеПланы T
                  WHERE U.КодТипаДопУслугиСотОператора LIKE T.КодТипаДопУслугиСотОператора + '%')
      AND U.От < GETDATE()
      AND (U.До IS NULL OR U.До > GETDATE())
),
СотрудникиНаДолжности(КодЛица, Сотрудник) AS (
    SELECT E.КодЛица, E.Сотрудник
    FROM vwДолжности P
    INNER JOIN Сотрудники E ON P.КодСотрудника = E.КодСотрудника
    WHERE P.КодЛица IN (SELECT КодЛицаЗаказчика FROM Договора)
      AND E.КодЛица IS NOT NULL
)
SELECT TOP (@LimitPlusOne) T0.КодЛица, T0.Лицо AS Кличка, T0.Компания
FROM (
    SELECT КодЛица, Сотрудник AS Лицо, 0 AS Компания FROM СотрудникиНаДолжности
    UNION
    SELECT D.КодЛицаЗаказчика, D.Заказчик, 1
    FROM Договора D
    WHERE EXISTS (
        SELECT 1 FROM vwSIMКарты S
        WHERE (@EquipmentId IS NULL OR S.КодОборудования = @EquipmentId)
          AND S.КодДоговора = D.КодДоговора
          AND EXISTS (SELECT 1 FROM SIMКартыДопУслуги U WHERE U.НомерТелефона = S.НомерТелефона)
          AND EXISTS (SELECT 1 FROM vwОборудование E
                      WHERE E.КодОборудования = S.КодОборудования AND E.Списано IS NULL)
    )
    UNION
    SELECT КодЛицаЗаказчика, Заказчик, 0 FROM Договора WHERE @CustomerType = 2
) T0
WHERE @Search = '' OR T0.Лицо LIKE '%' + @Search + '%'
ORDER BY T0.Компания DESC, T0.Лицо";

    /// <summary>Read-only предупреждение ПДн. {0} — сервер из DS_resource. Параметры: EquipmentId, ContractId, PersonId, TechnicalTariffs, BusinessToday.</summary>
    public const string SELECT_ЛицоПерсональныхДанныхСоответствие = @"
;WITH ТарифныеПланы(КодТипаДопУслугиСотОператора) AS (
    SELECT word -- шаблон технического тарифа
    FROM dbo.fn_SplitText(@TechnicalTariffs)
),
АктивныеТарифы(НомерТелефона) AS (
    SELECT U.НомерТелефона -- номер с активным техническим тарифом
    FROM vwSIMКартыДопУслугиСотОператора U
    WHERE EXISTS (SELECT 1 FROM ТарифныеПланы T
                  WHERE U.КодТипаДопУслугиСотОператора LIKE T.КодТипаДопУслугиСотОператора + '%')
      AND U.От < DATEADD(day, 1, @BusinessToday)
      AND (U.До IS NULL OR U.До > @BusinessToday)
)
SELECT CASE
    WHEN D.КодДокумента IS NULL THEN -1 -- договор не найден
    WHEN D.КодЛицаЗаказчика IS NULL THEN -2 -- договор без заказчика
    WHEN Subject.ТипЛица IS NULL THEN -3 -- лицо ПДн недоступно
    WHEN Subject.ТипЛица = 1 AND @PersonId <> D.КодЛицаЗаказчика THEN -4 -- юрлицо не является заказчиком
    WHEN @PersonId = D.КодЛицаЗаказчика
         AND COALESCE((SELECT P.ТипЛица FROM {0}.[Справочники].dbo.vwЛица P WHERE P.КодЛица = D.КодЛицаЗаказчика), 1) = 2 THEN 1 -- физлицо-заказчик
    WHEN @PersonId = D.КодЛицаЗаказчика AND EXISTS (
        SELECT 1 FROM vwSIMКарты S
        WHERE S.КодДоговора = D.КодДокумента
          AND (@EquipmentId IS NULL OR S.КодОборудования = @EquipmentId)
          AND EXISTS (SELECT 1 FROM АктивныеТарифы U WHERE U.НомерТелефона = S.НомерТелефона)
          AND EXISTS (SELECT 1 FROM vwОборудование E
                      WHERE E.КодОборудования = S.КодОборудования AND E.Списано IS NULL)) THEN 1 -- заказчик с техническим тарифом
    WHEN Subject.ТипЛица = 1 THEN -5 -- у юрлица-заказчика нет технического тарифа
    WHEN EXISTS (
        SELECT 1 FROM vwДолжности P
        INNER JOIN Сотрудники E ON P.КодСотрудника = E.КодСотрудника
        WHERE P.КодЛица = D.КодЛицаЗаказчика AND E.КодЛица = @PersonId) THEN 1 -- сотрудник заказчика
    ELSE 0 -- соответствие не подтверждено
END AS Eligibility
FROM (SELECT @ContractId AS КодДокумента) Requested
LEFT JOIN ДоговорыСвязи D ON D.КодДокумента = Requested.КодДокумента
OUTER APPLY (
    SELECT P.ТипЛица
    FROM {0}.[Справочники].dbo.vwЛица P
    WHERE P.КодЛица = @PersonId
) Subject";

    /// <summary>Лицо ПДн по идентификатору. Параметр: Id.</summary>
    public const string SELECT_ЛицоПерсональныхДанныхПоИдентификатору = @"
SELECT P.КодЛица, -- идентификатор лица
       COALESCE(E.Сотрудник, C.Кличка) AS Кличка -- отображаемое название
FROM (SELECT @Id AS КодЛица) P
LEFT JOIN Сотрудники E ON P.КодЛица = E.КодЛица
LEFT JOIN ЛицаЗаказчики C ON P.КодЛица = C.КодЛица";

    /// <summary>Лицо сотрудника. Параметр: EmployeeId.</summary>
    public const string SELECT_ЛицоСотрудника = @"
SELECT КодЛица -- идентификатор лица
FROM Сотрудники
WHERE КодСотрудника = @EmployeeId";

    internal const string SELECT_SimPhoneForServiceReset = """
        SELECT НомерТелефона FROM dbo.vwSIMКарты WHERE КодОборудования = @EquipmentId
        """;

    /// <summary>Дополнительные услуги текущей SIM. Параметры: EquipmentId, ShowHistory, ShowRequired, BusinessToday.</summary>
    public const string SELECT_SIMКартыДопУслугиСотОператора_КодОборудования = @"
SELECT U.КодSIMКартыДопУслугиСотОператора, -- идентификатор записи
       U.НомерТелефона, -- номер телефона
       U.КодТипаДопУслугиСотОператора, -- тип услуги
       U.ДопУслугаСотОператора, -- название услуги
       U.От, -- дата подключения
       DATEADD(day, -1, U.До) AS До, -- включительная дата прекращения
       CONVERT(datetime, NULL) AS ОтПлан, -- источник планового подключения в legacy отключён
       CONVERT(datetime, NULL) AS ДоПлан, -- источник планового отключения в legacy отключён
       U.СтоимостьВключения, -- стоимость включения
       U.СтоимостьВдень, -- стоимость в день
       U.СтоимостьВмесяц, -- стоимость в месяц
       CONVERT(bit, CASE WHEN T.КодОбязательнойУслугиДляКомпании IS NULL OR T.КодОбязательнойУслугиДляКомпании < 0
                         THEN 0 ELSE 1 END) AS КодОбязательнойУслугиДляКомпании, -- обязательная услуга
       CONVERT(tinyint, CASE WHEN T.КодОбязательнойУслугиДляКомпании < 0
                             THEN 1 ELSE 0 END) AS УслугуНеобходимоОтключить, -- услуга требует отключения
       ISNULL(R.Описание, '') AS ОбязательнаяУслуга, -- описание обязательной услуги
       T.ТарифныйПлан, -- признак тарифного плана
       U.Изменил, -- идентификатор изменившего
       ISNULL(CH.ФИО, '') AS ИзменилФИО, -- ФИО изменившего
       U.Изменено -- время изменения
FROM vwSIMКартыДопУслугиСотОператора U
LEFT JOIN ТипыДопУслугСотОператора T ON U.КодТипаДопУслугиСотОператора = T.КодТипаДопУслугиСотОператора
LEFT JOIN SIMКартыДопУслугиСотОператораОбязательные R ON T.КодОбязательнойУслугиДляКомпании = R.КодОбязательнойУслугиДляКомпании
LEFT JOIN Сотрудники CH ON U.Изменил = CH.КодСотрудника
WHERE EXISTS (SELECT 1 FROM vwSIMКарты S
              WHERE S.НомерТелефона = U.НомерТелефона AND S.КодОборудования = @EquipmentId)
  AND (@ShowHistory = 1 OR U.До IS NULL OR U.До > @BusinessToday)
  AND (@ShowRequired = 1 OR T.КодОбязательнойУслугиДляКомпании IS NULL OR T.КодОбязательнойУслугиДляКомпании < 0)
ORDER BY T.ТарифныйПлан DESC,
         CASE WHEN U.КодТипаДопУслугиСотОператора = '_BLOCK' THEN 0 ELSE 1 END,
         U.СтоимостьВмесяц DESC, U.ДопУслугаСотОператора";

    /// <summary>Типы дополнительных услуг сотового оператора.</summary>
    public const string SELECT_ТипыДопУслугСотОператора = @"
SELECT КодТипаДопУслугиСотОператора, -- строковый идентификатор
       ДопУслугаСотОператора, -- название
       СтоимостьВключения, -- стоимость включения
       СтоимостьВдень, -- стоимость в день
       СтоимостьВмесяц, -- стоимость в месяц
       ТарифныйПлан -- признак тарифного плана
FROM ТипыДопУслугСотОператора
ORDER BY ДопУслугаСотОператора";

    // For edits the identity must not depend on either the input values or the sizes of their SQL parameters.
    private const string INIT_ИдентичностьУслугиSIM = @"
DECLARE @EffectiveServiceType nvarchar(max) = @КодТипаДопУслугиСотОператора;
DECLARE @EffectiveServiceName nvarchar(max) = @ДопУслугаСотОператора;
";

    private const string SELECT_СохранённаяИдентичностьУслугиSIM = @"
    SELECT @EffectiveServiceType = S.КодТипаДопУслугиСотОператора, -- исходный тип услуги
           @EffectiveServiceName = S.ДопУслугаСотОператора -- исходное название услуги
    FROM vwSIMКартыДопУслугиСотОператора AS S WITH (UPDLOCK, HOLDLOCK)
    WHERE S.КодSIMКартыДопУслугиСотОператора = @КодSIMКартыДопУслугиСотОператора
      AND S.НомерТелефона = @НомерТелефона
      AND S.Изменено = @ИсходноеИзменено;
";

    /// <summary>Добавление или изменение услуги только для исходной актуальной SIM.</summary>
    public const string UPDATE_SIMКартыДопУслугиСотОператора = @"
SET NOCOUNT ON;
SET XACT_ABORT ON;
" + INIT_ИдентичностьУслугиSIM + @"
BEGIN TRY
    BEGIN TRANSACTION;
    IF ISNULL(@НомерТелефона, '') = ''
        SELECT @НомерТелефона = НомерТелефона FROM vwSIMКарты WHERE КодОборудования = @КодОборудования;
    IF NOT EXISTS (SELECT 1 FROM vwSIMКарты WITH (UPDLOCK, HOLDLOCK)
                   WHERE КодОборудования = @КодОборудования AND НомерТелефона = @НомерТелефона)
        RAISERROR('SIM или её привязка к оборудованию изменилась. Обновите данные.', 16, 1);
    IF ISNULL(@КодSIMКартыДопУслугиСотОператора, 0) <> 0
    BEGIN
" + SELECT_СохранённаяИдентичностьУслугиSIM + @"
        IF @@ROWCOUNT <> 1
            RAISERROR('Дополнительная услуга SIM была изменена или удалена другим пользователем.', 16, 1);
    END;
    IF EXISTS (SELECT 1 FROM vwSIMКартыДопУслугиСотОператора WITH (UPDLOCK, HOLDLOCK)
               WHERE ISNULL(КодТипаДопУслугиСотОператора, '') = ISNULL(@EffectiveServiceType, '')
                 AND ДопУслугаСотОператора = @EffectiveServiceName
                 AND НомерТелефона = @НомерТелефона
                 AND КодSIMКартыДопУслугиСотОператора <> ISNULL(@КодSIMКартыДопУслугиСотОператора, 0)
                 AND @От < ISNULL(До, '20500101')
                 AND От < ISNULL(@До, '20500101'))
        RAISERROR('Такая услуга уже добавлена на пересекающийся период.', 16, 1);
    IF @КодSIMКартыДопУслугиСотОператора IS NOT NULL AND @КодSIMКартыДопУслугиСотОператора <> 0
    BEGIN
        UPDATE vwSIMКартыДопУслугиСотОператора
        SET От = @От, -- дата подключения
            До = @До, -- эксклюзивная дата прекращения
            СтоимостьВключения = @СтоимостьВключения, -- стоимость включения
            СтоимостьВдень = @СтоимостьВдень, -- стоимость в день
            СтоимостьВмесяц = @СтоимостьВмесяц -- стоимость в месяц
        WHERE КодSIMКартыДопУслугиСотОператора = @КодSIMКартыДопУслугиСотОператора
          AND НомерТелефона = @НомерТелефона
          AND Изменено = @ИсходноеИзменено;
        IF @@ROWCOUNT <> 1
            RAISERROR('Дополнительная услуга SIM была изменена или удалена другим пользователем.', 16, 1);
        IF NOT EXISTS (
            SELECT CONVERT(varbinary(max), CONVERT(nvarchar(max), S.КодТипаДопУслугиСотОператора)), -- сохранённый тип
                   DATALENGTH(CONVERT(nvarchar(max), S.КодТипаДопУслугиСотОператора)), -- длина сохранённого типа
                   CONVERT(varbinary(max), CONVERT(nvarchar(max), S.ДопУслугаСотОператора)), -- сохранённое название
                   DATALENGTH(CONVERT(nvarchar(max), S.ДопУслугаСотОператора)) -- длина сохранённого названия
            FROM vwSIMКартыДопУслугиСотОператора AS S WITH (UPDLOCK, HOLDLOCK)
            WHERE S.КодSIMКартыДопУслугиСотОператора = @КодSIMКартыДопУслугиСотОператора
              AND S.НомерТелефона = @НомерТелефона
            INTERSECT
            SELECT CONVERT(varbinary(max), @EffectiveServiceType), -- исходный тип
                   DATALENGTH(@EffectiveServiceType), -- длина исходного типа
                   CONVERT(varbinary(max), @EffectiveServiceName), -- исходное название
                   DATALENGTH(@EffectiveServiceName) -- длина исходного названия
        )
            RAISERROR('База не подтвердила сохранение дополнительной услуги.', 16, 1);
    END
    ELSE
    BEGIN
        INSERT vwSIMКартыДопУслугиСотОператора (
            НомерТелефона, -- номер телефона
            КодТипаДопУслугиСотОператора, -- тип услуги
            ДопУслугаСотОператора, -- название
            От, -- дата подключения
            До, -- эксклюзивная дата прекращения
            СтоимостьВключения, -- стоимость включения
            СтоимостьВдень, -- стоимость в день
            СтоимостьВмесяц, -- стоимость в месяц
            Сохранено -- время сохранения UTC
        )
        SELECT @НомерТелефона, @КодТипаДопУслугиСотОператора, @ДопУслугаСотОператора, @От, @До,
               @СтоимостьВключения, @СтоимостьВдень, @СтоимостьВмесяц, GETUTCDATE()
        WHERE EXISTS (SELECT 1 FROM vwSIMКарты
                      WHERE КодОборудования = @КодОборудования AND НомерТелефона = @НомерТелефона);
        IF @@ROWCOUNT <> 1
            RAISERROR('Привязка SIM изменилась до добавления услуги.', 16, 1);
    END;
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    DECLARE @ErrorMessage nvarchar(4000) = ERROR_MESSAGE();
    DECLARE @ErrorSeverity int = ERROR_SEVERITY();
    DECLARE @ErrorState int = ERROR_STATE();
    RAISERROR(@ErrorMessage, @ErrorSeverity, @ErrorState);
END CATCH;";

    /// <summary>Сохраняет услугу актуальной SIM и подтверждает точный сохранённый ID в транзакции вызывающего кода.</summary>
    internal const string UPDATE_SIMКартыДопУслугиСотОператораEnlisted = """
DECLARE @Status int = 0;
DECLARE @ConfirmedServiceId int = NULL;
DECLARE @Affected int;
DECLARE @SavedAt datetime = NULL;
DECLARE @IsInsert bit = CASE WHEN ISNULL(@КодSIMКартыДопУслугиСотОператора, 0) = 0 THEN 1 ELSE 0 END;
""" + INIT_ИдентичностьУслугиSIM + """

IF ISNULL(@НомерТелефона, '') = ''
BEGIN
    SELECT @НомерТелефона = НомерТелефона
    FROM vwSIMКарты WITH (UPDLOCK, HOLDLOCK)
    WHERE КодОборудования = @КодОборудования;
    IF @@ROWCOUNT <> 1 SET @Status = 1;
END;

IF @Status = 0 AND NOT EXISTS (
    SELECT 1 FROM vwSIMКарты WITH (UPDLOCK, HOLDLOCK)
    WHERE КодОборудования = @КодОборудования AND НомерТелефона = @НомерТелефона
)
    SET @Status = 1;

IF @Status = 0 AND @IsInsert = 0
BEGIN
""" + SELECT_СохранённаяИдентичностьУслугиSIM + """
    IF @@ROWCOUNT <> 1 SET @Status = 3;
END;

IF @Status = 0 AND EXISTS (
    SELECT 1 FROM vwSIMКартыДопУслугиСотОператора WITH (UPDLOCK, HOLDLOCK)
    WHERE ISNULL(КодТипаДопУслугиСотОператора, '') = ISNULL(@EffectiveServiceType, '')
      AND ДопУслугаСотОператора = @EffectiveServiceName
      AND НомерТелефона = @НомерТелефона
      AND КодSIMКартыДопУслугиСотОператора <> ISNULL(@КодSIMКартыДопУслугиСотОператора, 0)
      AND @От < ISNULL(До, '20500101')
      AND От < ISNULL(@До, '20500101')
)
    SET @Status = 2;

IF @Status = 0 AND @IsInsert = 0
BEGIN
    UPDATE vwSIMКартыДопУслугиСотОператора
    SET От = @От, -- дата подключения
        До = @До, -- эксклюзивная дата прекращения
        СтоимостьВключения = @СтоимостьВключения, -- стоимость включения
        СтоимостьВдень = @СтоимостьВдень, -- стоимость в день
        СтоимостьВмесяц = @СтоимостьВмесяц -- стоимость в месяц
    WHERE КодSIMКартыДопУслугиСотОператора = @КодSIMКартыДопУслугиСотОператора
      AND НомерТелефона = @НомерТелефона
      AND Изменено = @ИсходноеИзменено;
    SET @Affected = @@ROWCOUNT;
    IF @Affected = 1
        SET @ConfirmedServiceId = @КодSIMКартыДопУслугиСотОператора;
    ELSE
        SET @Status = 3;
END
ELSE IF @Status = 0
BEGIN
    DECLARE @Before TABLE (ServiceId int NULL);
    DECLARE @Added TABLE (ServiceId int NULL);

    -- Блокируем диапазон всех услуг этого номера, включая пустой диапазон.
    INSERT @Before (ServiceId)
    SELECT КодSIMКартыДопУслугиСотОператора
    FROM vwSIMКартыДопУслугиСотОператора WITH (UPDLOCK, HOLDLOCK)
    WHERE НомерТелефона = @НомерТелефона;

    SET @SavedAt = GETUTCDATE();
    INSERT vwSIMКартыДопУслугиСотОператора (
        НомерТелефона, -- номер телефона
        КодТипаДопУслугиСотОператора, -- тип услуги
        ДопУслугаСотОператора, -- название
        От, -- дата подключения
        До, -- эксклюзивная дата прекращения
        СтоимостьВключения, -- стоимость включения
        СтоимостьВдень, -- стоимость в день
        СтоимостьВмесяц, -- стоимость в месяц
        Сохранено -- время сохранения UTC
    )
    SELECT @НомерТелефона, @КодТипаДопУслугиСотОператора, @ДопУслугаСотОператора, @От, @До,
           @СтоимостьВключения, @СтоимостьВдень, @СтоимостьВмесяц, @SavedAt
    WHERE EXISTS (SELECT 1 FROM vwSIMКарты
                  WHERE КодОборудования = @КодОборудования AND НомерТелефона = @НомерТелефона);
    SET @Affected = @@ROWCOUNT;

    IF @Affected <> 1
        SET @Status = 4;
    ELSE
    BEGIN
        INSERT @Added (ServiceId)
        SELECT КодSIMКартыДопУслугиСотОператора
        FROM vwSIMКартыДопУслугиСотОператора WITH (UPDLOCK, HOLDLOCK)
        WHERE НомерТелефона = @НомерТелефона
        EXCEPT SELECT ServiceId FROM @Before;

        IF (SELECT COUNT(*) FROM @Added) <> 1 OR EXISTS (
            SELECT 1 FROM @Before AS B WHERE NOT EXISTS (
                SELECT 1 FROM vwSIMКартыДопУслугиСотОператора WITH (UPDLOCK, HOLDLOCK)
                WHERE НомерТелефона = @НомерТелефона AND КодSIMКартыДопУслугиСотОператора = B.ServiceId))
            SET @Status = 5;
        ELSE
            SELECT @ConfirmedServiceId = ServiceId FROM @Added;
    END;
END;

-- Сначала получаем точный ID, затем проверяем все записанные значения с учётом NULL.
IF @Status = 0
   AND (@ConfirmedServiceId IS NULL OR @ConfirmedServiceId <= 0
        OR NOT EXISTS (SELECT 1 FROM vwSIMКарты WITH (UPDLOCK, HOLDLOCK)
                       WHERE КодОборудования = @КодОборудования AND НомерТелефона = @НомерТелефона)
        OR (SELECT COUNT(*) FROM vwSIMКартыДопУслугиСотОператора WITH (UPDLOCK, HOLDLOCK)
            WHERE КодSIMКартыДопУслугиСотОператора = @ConfirmedServiceId AND НомерТелефона = @НомерТелефона) <> 1
        OR NOT EXISTS (
            SELECT CONVERT(varbinary(max), CONVERT(nvarchar(max), КодТипаДопУслугиСотОператора)), DATALENGTH(CONVERT(nvarchar(max), КодТипаДопУслугиСотОператора)), CONVERT(varbinary(max), CONVERT(nvarchar(max), ДопУслугаСотОператора)), DATALENGTH(CONVERT(nvarchar(max), ДопУслугаСотОператора)),
                   От, До, СтоимостьВключения, СтоимостьВдень, СтоимостьВмесяц
            FROM vwSIMКартыДопУслугиСотОператора WITH (UPDLOCK, HOLDLOCK)
            WHERE КодSIMКартыДопУслугиСотОператора = @ConfirmedServiceId
              AND НомерТелефона = @НомерТелефона
              AND (@IsInsert = 0 OR Сохранено = @SavedAt)
            INTERSECT
            SELECT CONVERT(varbinary(max), @EffectiveServiceType), DATALENGTH(@EffectiveServiceType),
                   CONVERT(varbinary(max), @EffectiveServiceName), DATALENGTH(@EffectiveServiceName),
                   @От, @До, @СтоимостьВключения, @СтоимостьВдень, @СтоимостьВмесяц
        ))
    SET @Status = 5;

SELECT @Status AS Status, -- итог в транзакции вызывающего кода
       CASE WHEN @Status = 0 THEN @ConfirmedServiceId END AS ConfirmedServiceId; -- доказанный ID услуги
""";

    /// <summary>Лицензия оборудования. Параметр: EquipmentId.</summary>
    public const string SELECT_Soft_КодОборудования = @"
SELECT S.КодОборудования, -- оборудование
       S.КодТипаЛицензирования, -- тип лицензирования
       T.ТипЛицензирования, -- название типа
       S.НомерЛицензиата, -- номер лицензиата
       S.URLПроверкиЛицензии, -- URL проверки
       S.КоличествоСерверов, -- количество серверов
       S.КоличествоКлиентов, -- количество клиентов
       S.ДействуетОт, -- начало действия
       DATEADD(day, -1, S.ДействуетДо) AS ДействуетДо, -- включительное окончание
       S.Дистрибутив, -- дистрибутив
       S.Изменил, -- идентификатор изменившего
       ISNULL(CH.ФИО, '') AS ИзменилФИО, -- ФИО изменившего
       S.Изменено -- время изменения
FROM vwSoft S
INNER JOIN ТипыЛицензирования T ON S.КодТипаЛицензирования = T.КодТипаЛицензирования
LEFT JOIN Сотрудники CH ON S.Изменил = CH.КодСотрудника
WHERE S.КодОборудования = @EquipmentId";

    private const string SELECT_ТипыЛицензирования_Поля = @"
SELECT КодТипаЛицензирования, -- идентификатор
       ТипЛицензирования + ' (' + Компания + ')' AS Наименование, -- отображаемое название
       Описание, -- пояснение типа лицензии
       Временная, -- временная лицензия
       Перепродажа -- перепродажа
FROM ТипыЛицензирования";

    /// <summary>Типы лицензирования с пояснением.</summary>
    public const string SELECT_ТипыЛицензирования = SELECT_ТипыЛицензирования_Поля + "\nORDER BY ТипЛицензирования, Компания";

    /// <summary>Проверяет действующие правила выбранного типа перед сохранением лицензии.</summary>
    internal const string SELECT_ID_ТипЛицензирования = SELECT_ТипыЛицензирования_Поля + "\nWHERE КодТипаЛицензирования = @Id";

    /// <summary>Добавление новой или обновление исходной лицензии.</summary>
    public const string UPDATE_Soft = @"
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRY
    BEGIN TRANSACTION;
    IF @ОжидаетсяСуществующий = 1
    BEGIN
        UPDATE vwSoft
        SET КодТипаЛицензирования = @КодТипаЛицензирования, -- тип
            НомерЛицензиата = @НомерЛицензиата, -- номер лицензиата
            URLПроверкиЛицензии = @URLПроверкиЛицензии, -- URL проверки
            КоличествоСерверов = @КоличествоСерверов, -- серверы
            КоличествоКлиентов = @КоличествоКлиентов, -- клиенты
            ДействуетОт = @ДействуетОт, -- начало
            ДействуетДо = @ДействуетДо, -- эксклюзивное окончание
            Дистрибутив = @Дистрибутив -- дистрибутив
        WHERE КодОборудования = @КодОборудования
          AND Изменено = @ИсходноеИзменено;
        IF @@ROWCOUNT <> 1
            RAISERROR('Лицензия была изменена или удалена другим пользователем.', 16, 1);
    END
    ELSE
    BEGIN
        IF EXISTS (SELECT 1 FROM vwSoft WITH (UPDLOCK, HOLDLOCK) WHERE КодОборудования = @КодОборудования)
            RAISERROR('Лицензия уже добавлена другим пользователем.', 16, 1);
        INSERT vwSoft (
            КодОборудования, -- оборудование
            КодТипаЛицензирования, -- тип
            НомерЛицензиата, -- номер лицензиата
            URLПроверкиЛицензии, -- URL проверки
            КоличествоСерверов, -- серверы
            КоличествоКлиентов, -- клиенты
            ДействуетОт, -- начало
            ДействуетДо, -- эксклюзивное окончание
            Дистрибутив -- дистрибутив
        )
        VALUES (@КодОборудования, @КодТипаЛицензирования, @НомерЛицензиата, @URLПроверкиЛицензии,
                @КоличествоСерверов, @КоличествоКлиентов, @ДействуетОт, @ДействуетДо, @Дистрибутив);
    END;
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    DECLARE @ErrorMessage nvarchar(4000) = ERROR_MESSAGE();
    DECLARE @ErrorSeverity int = ERROR_SEVERITY();
    DECLARE @ErrorState int = ERROR_STATE();
    RAISERROR(@ErrorMessage, @ErrorSeverity, @ErrorState);
END CATCH;";

    /// <summary>Добавляет или обновляет лицензию и подтверждает точную строку в транзакции вызывающего кода.</summary>
    internal const string UPDATE_SoftEnlisted = """
DECLARE @Affected int;

IF @КодОборудования IS NULL OR @КодОборудования <= 0
BEGIN
    SELECT CAST(0 AS int) AS ConfirmedEquipmentId;
    RETURN;
END;

IF @ОжидаетсяСуществующий = 1
BEGIN
    UPDATE vwSoft
    SET КодТипаЛицензирования = @КодТипаЛицензирования, -- тип
        НомерЛицензиата = @НомерЛицензиата, -- номер лицензиата
        URLПроверкиЛицензии = @URLПроверкиЛицензии, -- URL проверки
        КоличествоСерверов = @КоличествоСерверов, -- серверы
        КоличествоКлиентов = @КоличествоКлиентов, -- клиенты
        ДействуетОт = @ДействуетОт, -- начало
        ДействуетДо = @ДействуетДо, -- эксклюзивное окончание
        Дистрибутив = @Дистрибутив -- дистрибутив
    WHERE КодОборудования = @КодОборудования
      AND Изменено = @ИсходноеИзменено;
    SET @Affected = @@ROWCOUNT;
END
ELSE
BEGIN
    IF EXISTS (SELECT 1 FROM vwSoft WITH (UPDLOCK, HOLDLOCK) WHERE КодОборудования = @КодОборудования)
    BEGIN
        SELECT CAST(0 AS int) AS ConfirmedEquipmentId;
        RETURN;
    END;

    INSERT vwSoft (
        КодОборудования, -- оборудование
        КодТипаЛицензирования, -- тип
        НомерЛицензиата, -- номер лицензиата
        URLПроверкиЛицензии, -- URL проверки
        КоличествоСерверов, -- серверы
        КоличествоКлиентов, -- клиенты
        ДействуетОт, -- начало
        ДействуетДо, -- эксклюзивное окончание
        Дистрибутив -- дистрибутив
    )
    VALUES (@КодОборудования, @КодТипаЛицензирования, @НомерЛицензиата, @URLПроверкиЛицензии,
            @КоличествоСерверов, @КоличествоКлиентов, @ДействуетОт, @ДействуетДо, @Дистрибутив);
    SET @Affected = @@ROWCOUNT;
END;

-- INTERSECT сравнивает nullable даты и количество, а текст проверяется побайтно.
SELECT CASE WHEN @Affected = 1
    AND (SELECT COUNT(*) FROM vwSoft WITH (UPDLOCK, HOLDLOCK) WHERE КодОборудования = @КодОборудования) = 1
    AND EXISTS (
        SELECT КодОборудования, КодТипаЛицензирования, КоличествоСерверов, КоличествоКлиентов, ДействуетОт, ДействуетДо,
               CONVERT(varbinary(max), ISNULL(CONVERT(nvarchar(max), НомерЛицензиата), N'')),
               DATALENGTH(ISNULL(CONVERT(nvarchar(max), НомерЛицензиата), N'')),
               CONVERT(varbinary(max), ISNULL(CONVERT(nvarchar(max), URLПроверкиЛицензии), N'')),
               DATALENGTH(ISNULL(CONVERT(nvarchar(max), URLПроверкиЛицензии), N'')),
               CONVERT(varbinary(max), ISNULL(CONVERT(nvarchar(max), Дистрибутив), N'')),
               DATALENGTH(ISNULL(CONVERT(nvarchar(max), Дистрибутив), N''))
        FROM vwSoft WITH (UPDLOCK, HOLDLOCK)
        WHERE КодОборудования = @КодОборудования
        INTERSECT
        SELECT @КодОборудования, @КодТипаЛицензирования, @КоличествоСерверов, @КоличествоКлиентов, @ДействуетОт, @ДействуетДо,
               CONVERT(varbinary(max), CONVERT(nvarchar(max), @НомерЛицензиата)),
               DATALENGTH(CONVERT(nvarchar(max), @НомерЛицензиата)),
               CONVERT(varbinary(max), CONVERT(nvarchar(max), @URLПроверкиЛицензии)),
               DATALENGTH(CONVERT(nvarchar(max), @URLПроверкиЛицензии)),
               CONVERT(varbinary(max), CONVERT(nvarchar(max), @Дистрибутив)),
               DATALENGTH(CONVERT(nvarchar(max), @Дистрибутив))
    ) THEN @КодОборудования ELSE 0 END AS ConfirmedEquipmentId;
""";

    /// <summary>Установленное ПО оборудования. Параметр: EquipmentId.</summary>
    public const string SELECT_ПО_КодОборудования = @"
SELECT U.КодОборудованияПО, -- идентификатор установки
       U.КодОборудования, -- оборудование
       U.КодПО, -- программное обеспечение
       M.МодельОборудования AS НазваниеПО, -- название ПО
       U.От, -- дата установки
       DATEADD(day, -1, U.До) AS До, -- включительная деинсталляция
       CONVERT(tinyint, CASE WHEN U.До IS NULL THEN 0 ELSE 1 END) AS Деинсталировано, -- признак деинсталляции
       U.Установлено, -- установленная версия
       U.Дистрибутив, -- дистрибутив
       U.Примечания, -- примечания
       U.Изменил, -- идентификатор изменившего
       ISNULL(CH.ФИО, '') AS ИзменилФИО, -- ФИО изменившего
       U.Изменено -- время изменения
FROM vwОборудованиеПО U
LEFT JOIN vwОборудование E ON U.КодПО = E.КодОборудования
LEFT JOIN МоделиОборудования M ON E.КодМоделиОборудования = M.КодМоделиОборудования
LEFT JOIN Сотрудники CH ON U.Изменил = CH.КодСотрудника
WHERE U.КодОборудования = @EquipmentId
ORDER BY U.От";

    /// <summary>Программное оборудование для выбора. Параметры: Search, LimitPlusOne.</summary>
    public const string SELECT_ПрограммноеОборудование = @"
SELECT TOP (@LimitPlusOne)
       E.КодОборудования, -- идентификатор ПО
       T.ТипОборудования + ' ' + M.МодельОборудования + ISNULL(' (' + NULLIF(E.SN, '') + ')', '') AS ОтображаемоеНазвание, -- отображаемое название
       M.МодельОборудования -- модель для поля «Установлено»
FROM vwОборудование E
INNER JOIN МоделиОборудования M ON E.КодМоделиОборудования = M.КодМоделиОборудования
INNER JOIN ТипыОборудования T ON M.КодТипаОборудования = T.КодТипаОборудования
WHERE T.КодТипаОборудования > 200
  AND E.Списано IS NULL
  AND (@Search = '' OR T.ТипОборудования LIKE '%' + @Search + '%'
       OR M.МодельОборудования LIKE '%' + @Search + '%' OR E.SN LIKE '%' + @Search + '%')
ORDER BY T.ТипОборудования, M.МодельОборудования";

    /// <summary>Программное оборудование по идентификатору. Параметр: Id.</summary>
    public const string SELECT_ПрограммноеОборудованиеПоИдентификатору = @"
SELECT E.КодОборудования, -- идентификатор ПО
       T.ТипОборудования + ' ' + M.МодельОборудования + ISNULL(' (' + NULLIF(E.SN, '') + ')', '') AS ОтображаемоеНазвание, -- отображаемое название
       M.МодельОборудования -- модель для поля «Установлено»
FROM vwОборудование E
INNER JOIN МоделиОборудования M ON E.КодМоделиОборудования = M.КодМоделиОборудования
INNER JOIN ТипыОборудования T ON M.КодТипаОборудования = T.КодТипаОборудования
WHERE T.КодТипаОборудования > 200
  AND E.КодОборудования = @Id";

    /// <summary>Добавление установленного ПО с эксклюзивной датой деинсталляции.</summary>
    public const string INSERT_ОборудованиеПО = @"
INSERT vwОборудованиеПО (
    КодОборудования, -- оборудование
    КодПО, -- программное обеспечение
    От, -- дата установки
    До, -- эксклюзивная дата деинсталляции
    Установлено, -- установленная версия
    Дистрибутив, -- дистрибутив
    Примечания -- примечания
)
VALUES (@КодОборудования, @КодПО, @От, CASE WHEN @До IS NOT NULL THEN DATEADD(day, 1, @До) ELSE NULL END,
        @Установлено, @Дистрибутив, @Примечания)";

    private const string ОборудованиеПО_ПроверкаСохранённыхПолей = @"
  AND U.КодПО = @КодПО -- выбранное ПО
  AND U.От = @От -- дата установки
  AND ((U.До IS NULL AND @До IS NULL) OR U.До = DATEADD(day, 1, @До)) -- эксклюзивная деинсталляция
  AND EXISTS
  (
      -- Сравниваем точное содержимое и длину строк независимо от collation.
      -- NULL в необязательном примечании эквивалентен пустому тексту формы.
      SELECT CONVERT(varbinary(max), CONVERT(nvarchar(max), U.Установлено)), -- установленная версия
             DATALENGTH(CONVERT(nvarchar(max), U.Установлено)), -- длина версии
             CONVERT(varbinary(max), CONVERT(nvarchar(max), U.Дистрибутив)), -- дистрибутив
             DATALENGTH(CONVERT(nvarchar(max), U.Дистрибутив)), -- длина дистрибутива
             CONVERT(varbinary(max), ISNULL(CONVERT(nvarchar(max), U.Примечания), N'')), -- примечания
             DATALENGTH(ISNULL(CONVERT(nvarchar(max), U.Примечания), N'')) -- длина примечаний
      INTERSECT
      SELECT CONVERT(varbinary(max), CONVERT(nvarchar(max), @Установлено)), -- ожидаемая версия
             DATALENGTH(CONVERT(nvarchar(max), @Установлено)), -- длина ожидаемой версии
             CONVERT(varbinary(max), CONVERT(nvarchar(max), @Дистрибутив)), -- ожидаемый дистрибутив
             DATALENGTH(CONVERT(nvarchar(max), @Дистрибутив)), -- длина ожидаемого дистрибутива
             CONVERT(varbinary(max), ISNULL(CONVERT(nvarchar(max), @Примечания), N'')), -- ожидаемые примечания
             DATALENGTH(ISNULL(CONVERT(nvarchar(max), @Примечания), N'')) -- длина ожидаемых примечаний
  )";

    /// <summary>Добавляет установку в открытой транзакции и возвращает единственный новый сохранённый ключ.</summary>
    internal const string INSERT_ОборудованиеПОEnlisted = @"
SET NOCOUNT ON;
DECLARE @BeforeSoftwareKeys TABLE (КодОборудованияПО int NOT NULL PRIMARY KEY);
DECLARE @NewSoftwareKeys TABLE (КодОборудованияПО int NOT NULL);
DECLARE @SavedSoftwareId int = 0;

-- Фиксируем диапазон оборудования, включая случай отсутствия записей.
INSERT INTO @BeforeSoftwareKeys (КодОборудованияПО) -- исходные ключи установок
SELECT U.КодОборудованияПО -- ключ установки
FROM dbo.vwОборудованиеПО AS U WITH (UPDLOCK, HOLDLOCK)
WHERE U.КодОборудования = @КодОборудования
OPTION (EXPAND VIEWS);
" + INSERT_ОборудованиеПО + @";

-- Результат берём из сохранённых строк представления после выполнения триггеров.
INSERT INTO @NewSoftwareKeys (КодОборудованияПО) -- новые ключи установок
SELECT U.КодОборудованияПО -- ключ установки
FROM dbo.vwОборудованиеПО AS U WITH (UPDLOCK, HOLDLOCK)
WHERE U.КодОборудования = @КодОборудования
  AND NOT EXISTS
      (SELECT 1 FROM @BeforeSoftwareKeys AS B WHERE B.КодОборудованияПО = U.КодОборудованияПО)
OPTION (EXPAND VIEWS);

IF (SELECT COUNT(*) FROM @NewSoftwareKeys) <> 1 OR EXISTS
(
    SELECT 1
    FROM @BeforeSoftwareKeys AS B
    WHERE NOT EXISTS
        (SELECT 1 FROM dbo.vwОборудованиеПО AS U WITH (UPDLOCK, HOLDLOCK)
         WHERE U.КодОборудования = @КодОборудования AND U.КодОборудованияПО = B.КодОборудованияПО)
)
BEGIN
    SELECT CAST(0 AS int) AS ConfirmedInstallationId; -- количество новых ключей не подтверждено либо исчезла исходная запись
    RETURN;
END;

SELECT @SavedSoftwareId = КодОборудованияПО FROM @NewSoftwareKeys; -- доказанный новый ключ
SELECT CASE WHEN @SavedSoftwareId > 0 AND
    (SELECT COUNT(*) FROM dbo.vwОборудованиеПО AS U WITH (UPDLOCK, HOLDLOCK)
     WHERE U.КодОборудованияПО = @SavedSoftwareId AND U.КодОборудования = @КодОборудования" +
        ОборудованиеПО_ПроверкаСохранённыхПолей + @") = 1
    THEN @SavedSoftwareId ELSE 0 END AS ConfirmedInstallationId; -- точный подтверждённый ключ или отказ";

    private const string UPDATE_ID_ОборудованиеПО_Поля = @"
UPDATE vwОборудованиеПО
SET КодПО = @КодПО, -- программное обеспечение
    От = @От, -- дата установки
    До = CASE WHEN @До IS NOT NULL THEN DATEADD(day, 1, @До) ELSE NULL END, -- эксклюзивная деинсталляция
    Установлено = @Установлено, -- установленная версия
    Дистрибутив = @Дистрибутив, -- дистрибутив
    Примечания = @Примечания -- примечания
WHERE КодОборудованияПО = @КодОборудованияПО
  AND КодОборудования = @ИсходныйКодОборудования
  AND Изменено = @ИсходноеИзменено;";

    /// <summary>Обновляет неизменённую установку в открытой транзакции и возвращает исходный ключ после проверки.</summary>
    internal const string UPDATE_ID_ОборудованиеПОEnlisted = @"
SET NOCOUNT ON;
IF @КодОборудованияПО <= 0 OR @КодОборудования <> @ИсходныйКодОборудования OR
    (SELECT COUNT(*) FROM dbo.vwОборудованиеПО AS U WITH (UPDLOCK, HOLDLOCK)
     WHERE U.КодОборудованияПО = @КодОборудованияПО
       AND U.КодОборудования = @ИсходныйКодОборудования
       AND U.Изменено = @ИсходноеИзменено) <> 1
BEGIN
    SELECT CAST(0 AS int) AS ConfirmedInstallationId; -- исходная запись изменилась, исчезла или не принадлежит оборудованию
    RETURN;
END;
" + UPDATE_ID_ОборудованиеПО_Поля + @"
IF @@ROWCOUNT <> 1
BEGIN
    SELECT CAST(0 AS int) AS ConfirmedInstallationId; -- условный UPDATE не подтвердил изменение ровно одной записи
    RETURN;
END;
SELECT CASE WHEN
    (SELECT COUNT(*) FROM dbo.vwОборудованиеПО AS U WITH (UPDLOCK, HOLDLOCK)
     WHERE U.КодОборудованияПО = @КодОборудованияПО AND U.КодОборудования = @ИсходныйКодОборудования" +
        ОборудованиеПО_ПроверкаСохранённыхПолей + @") = 1
    THEN @КодОборудованияПО ELSE 0 END AS ConfirmedInstallationId; -- точный подтверждённый ключ или отказ";

    /// <summary>Обновление исходной установки ПО без переноса на другое оборудование.</summary>
    public const string UPDATE_ID_ОборудованиеПО = @"
SET XACT_ABORT ON;
BEGIN TRANSACTION;
" + UPDATE_ID_ОборудованиеПО_Поля + @"
IF @@ROWCOUNT <> 1
BEGIN
    ROLLBACK TRANSACTION;
    RAISERROR('Установка ПО была изменена, удалена или принадлежит другому оборудованию.', 16, 1);
    RETURN;
END;
COMMIT TRANSACTION;";

    /// <summary>История бухгалтерского учёта. Параметр: EquipmentId.</summary>
    public const string SELECT_ОборудованиеБухУчета_КодОборудования = @"
SELECT A.КодОборудованияБухУчета, -- идентификатор записи
       A.КодОборудования, -- оборудование
       A.КодЛица AS КодБухгалтерии, -- бухгалтерия-владелец
       ISNULL(B.Кличка, '') AS Бухгалтерия, -- название бухгалтерии
       A.Материал, -- материал или основное средство
       A.КодЛицаАрендатора, -- арендатор
       ISNULL(T.Кличка, '') AS Арендатор, -- название арендатора
       CASE WHEN A.Материал = 1 THEN 'Материал' ELSE A.ИнвентарныйНомер END AS ИнвентарныйНомер, -- номер
       A.От AS ДатаПоступления, -- поступление
       A.КодДокументаПоступления, -- документ поступления
       A.До AS ДатаСписания, -- списание
       A.КодДокументаСписания, -- документ списания
       A.Примечания, -- примечания
       A.Изменил, -- идентификатор изменившего
       ISNULL(CH.ФИО, '') AS ИзменилФИО, -- ФИО изменившего
       A.Изменено -- время изменения
FROM ОборудованиеБухУчета A
LEFT JOIN ЛицаЗаказчики B ON A.КодЛица = B.КодЛица
LEFT JOIN ЛицаЗаказчики T ON A.КодЛицаАрендатора = T.КодЛица
LEFT JOIN Сотрудники CH ON A.Изменил = CH.КодСотрудника
WHERE A.КодОборудования = @EquipmentId
ORDER BY A.От";

    /// <summary>Добавление записи бухгалтерского учёта.</summary>
    public const string INSERT_ОборудованиеБухУчета = @"
INSERT ОборудованиеБухУчета (
    КодОборудования, -- оборудование
    КодЛица, -- бухгалтерия-владелец
    Материал, -- материал или основное средство
    КодЛицаАрендатора, -- арендатор
    ИнвентарныйНомер, -- инвентарный номер
    От, -- дата поступления
    КодДокументаПоступления, -- документ поступления
    До, -- дата списания
    КодДокументаСписания, -- документ списания
    Примечания -- примечания
)
VALUES (@КодОборудования, @КодЛица, @Материал, @КодЛицаАрендатора, @ИнвентарныйНомер,
        @От, @КодДокументаПоступления, @До, @КодДокументаСписания, @Примечания)";

    /// <summary>Атомарно обновляет существующую запись бухучёта по ID, оборудованию, версии, правам обоих владельцев и доступности документов. {1} — сервер из DS_doc.</summary>
    public const string UPDATE_ID_ОборудованиеБухУчета = @"
SET NOCOUNT ON;
BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @ActualEquipmentId int = NULL;
    DECLARE @ActualOwnerId int = NULL;
    DECLARE @ActualChangedAt datetime = NULL;
    SELECT @ActualEquipmentId = КодОборудования,
           @ActualOwnerId = КодЛица,
           @ActualChangedAt = Изменено
    FROM ОборудованиеБухУчета WITH (UPDLOCK, HOLDLOCK)
    WHERE КодОборудованияБухУчета = @КодОборудованияБухУчета;
    IF @ActualEquipmentId IS NULL OR @ActualEquipmentId <> @КодОборудования OR @ActualChangedAt <> @ExpectedChangedAt
    BEGIN ROLLBACK TRANSACTION; SELECT 1; RETURN; END; -- запись отсутствует, перенесена или изменена
    IF @ActualOwnerId IS NULL OR dbo.fn_БухгалтерскийУчет(@ActualOwnerId) <> 1
       OR NOT EXISTS (SELECT 1 FROM fn_ТекущиеРоли()
                      WHERE КодРоли IN (@RoleIdPrimary, @RoleIdSecondary)
                        AND КодЛица IN (0, @ActualOwnerId))
    BEGIN ROLLBACK TRANSACTION; SELECT 2; RETURN; END; -- нет права по фактическому владельцу
    IF @КодЛица IS NULL OR dbo.fn_БухгалтерскийУчет(@КодЛица) <> 1
       OR NOT EXISTS (SELECT 1 FROM fn_ТекущиеРоли()
                      WHERE КодРоли IN (@RoleIdPrimary, @RoleIdSecondary)
                        AND КодЛица IN (0, @КодЛица))
    BEGIN ROLLBACK TRANSACTION; SELECT 3; RETURN; END; -- нет права по новому владельцу
    IF (@КодДокументаСписания IS NOT NULL AND NOT EXISTS (
            SELECT 1 FROM {1}.[Документы].dbo.vwДокументы WHERE КодДокумента = @КодДокументаСписания))
       OR (@КодДокументаПоступления IS NOT NULL AND NOT EXISTS (
            SELECT 1 FROM {1}.[Документы].dbo.vwДокументы WHERE КодДокумента = @КодДокументаПоступления))
    BEGIN ROLLBACK TRANSACTION; SELECT 4; RETURN; END; -- документ недоступен текущему пользователю
    UPDATE ОборудованиеБухУчета
    SET КодОборудования = @КодОборудования, -- оборудование
        КодЛица = @КодЛица, -- бухгалтерия-владелец
        Материал = @Материал, -- материал или основное средство
        КодЛицаАрендатора = @КодЛицаАрендатора, -- арендатор
        ИнвентарныйНомер = @ИнвентарныйНомер, -- инвентарный номер
        От = @От, -- поступление
        КодДокументаПоступления = @КодДокументаПоступления, -- документ поступления
        До = @До, -- списание
        КодДокументаСписания = @КодДокументаСписания, -- документ списания
        Примечания = @Примечания -- примечания
    WHERE КодОборудованияБухУчета = @КодОборудованияБухУчета;
    IF @@ROWCOUNT <> 1
    BEGIN ROLLBACK TRANSACTION; SELECT 5; RETURN; END; -- обновлено нечисло строк
    COMMIT TRANSACTION;
    SELECT 0; -- запись обновлена
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    DECLARE @ErrorMessage nvarchar(4000) = ERROR_MESSAGE();
    DECLARE @ErrorSeverity int = ERROR_SEVERITY();
    DECLARE @ErrorState int = ERROR_STATE();
    RAISERROR(@ErrorMessage, @ErrorSeverity, @ErrorState);
END CATCH;";

    /// <summary>Атомарно удаляет подтверждённую последнюю запись бухучёта после проверки актуального владельца и ролей без изменения настроек SQL-сессии.</summary>
    public const string DELETE_КодОборудования_ОборудованиеБухУчета = @"
SET NOCOUNT ON;
BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @LatestId int = NULL; -- актуальный идентификатор последней записи
    DECLARE @ActualOwnerId int = NULL; -- актуальный владелец последней записи
    SELECT TOP 1
           @LatestId = КодОборудованияБухУчета, -- идентификатор записи
           @ActualOwnerId = КодЛица -- бухгалтерия-владелец
    FROM ОборудованиеБухУчета WITH (UPDLOCK, HOLDLOCK)
    WHERE КодОборудования = @КодОборудования
    ORDER BY От DESC, КодОборудованияБухУчета DESC;
    IF @LatestId IS NULL
    BEGIN ROLLBACK TRANSACTION; SELECT 1; RETURN; END; -- история пуста
    IF @LatestId <> @КодОборудованияБухУчета
    BEGIN ROLLBACK TRANSACTION; SELECT 2; RETURN; END; -- подтверждённая запись устарела
    IF @ActualOwnerId IS NULL OR dbo.fn_БухгалтерскийУчет(@ActualOwnerId) <> 1
       OR NOT EXISTS (SELECT 1 FROM fn_ТекущиеРоли()
                      WHERE КодРоли IN (@RoleIdPrimary, @RoleIdSecondary)
                        AND КодЛица IN (0, @ActualOwnerId))
    BEGIN ROLLBACK TRANSACTION; SELECT 3; RETURN; END; -- нет права у актуального владельца
    DELETE ОборудованиеБухУчета
    WHERE КодОборудованияБухУчета = @LatestId
      AND КодОборудования = @КодОборудования;
    COMMIT TRANSACTION;
    SELECT 0; -- запись удалена
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    DECLARE @ErrorMessage nvarchar(4000) = ERROR_MESSAGE();
    DECLARE @ErrorSeverity int = ERROR_SEVERITY();
    DECLARE @ErrorState int = ERROR_STATE();
    RAISERROR(@ErrorMessage, @ErrorSeverity, @ErrorState);
END CATCH;";

    /// <summary>Добавляет запись учёта и возвращает точный сохранённый идентификатор и владельца.</summary>
    internal const string INSERT_ОборудованиеБухУчетаEnlisted = """
DECLARE @Status int = 0;
DECLARE @ConfirmedAccountingId int = NULL;
DECLARE @EffectiveOwnerId int = NULL;
DECLARE @Inserted TABLE (AccountingId int NULL);

INSERT ОборудованиеБухУчета (
    КодОборудования,           -- оборудование
    КодЛица,                   -- бухгалтерия-владелец
    Материал,                  -- материал или основное средство
    КодЛицаАрендатора,         -- арендатор
    ИнвентарныйНомер,          -- инвентарный номер
    От,                        -- дата поступления
    КодДокументаПоступления,   -- документ поступления
    До,                        -- дата списания
    КодДокументаСписания,      -- документ списания
    Примечания                 -- примечания
)
OUTPUT INSERTED.КодОборудованияБухУчета INTO @Inserted (AccountingId)
VALUES (@КодОборудования, @КодЛица, @Материал, @КодЛицаАрендатора, @ИнвентарныйНомер,
        @От, @КодДокументаПоступления, @До, @КодДокументаСписания, @Примечания);

IF (SELECT COUNT(*) FROM @Inserted) <> 1
    SET @Status = 5;
ELSE
BEGIN
    SELECT @ConfirmedAccountingId = AccountingId FROM @Inserted;
    IF @ConfirmedAccountingId IS NULL OR @ConfirmedAccountingId <= 0
        SET @Status = 5;
    ELSE
    BEGIN
        SELECT @EffectiveOwnerId = КодЛица
        FROM ОборудованиеБухУчета WITH (UPDLOCK, HOLDLOCK)
        WHERE КодОборудованияБухУчета = @ConfirmedAccountingId
          AND КодОборудования = @КодОборудования
          AND КодЛица = @КодЛица;
        IF @EffectiveOwnerId IS NULL SET @Status = 5;
    END;
END;

SELECT @Status AS Status,                                 -- итог операции
       CASE WHEN @Status = 0 THEN @ConfirmedAccountingId END AS ConfirmedAccountingId, -- сохранённая запись
       CAST(NULL AS int) AS OriginalOwnerId,              -- до вставки строки не было
       CASE WHEN @Status = 0 THEN @EffectiveOwnerId END AS EffectiveOwnerId; -- сохранённый владелец
""";

    /// <summary>Обновляет запись по исходной версии и правам обоих владельцев в транзакции вызывающего кода. {1} — сервер из DS_doc.</summary>
    internal const string UPDATE_ID_ОборудованиеБухУчетаEnlisted = """
DECLARE @Status int = 0;
DECLARE @ActualEquipmentId int = NULL;
DECLARE @ActualOwnerId int = NULL;
DECLARE @ActualChangedAt datetime = NULL;
DECLARE @EffectiveOwnerId int = NULL;

SELECT @ActualEquipmentId = КодОборудования,
       @ActualOwnerId = КодЛица,
       @ActualChangedAt = Изменено
FROM ОборудованиеБухУчета WITH (UPDLOCK, HOLDLOCK)
WHERE КодОборудованияБухУчета = @КодОборудованияБухУчета;

IF @ActualEquipmentId IS NULL OR @ActualEquipmentId <> @КодОборудования
   OR @ActualChangedAt IS NULL OR @ExpectedChangedAt IS NULL OR @ActualChangedAt <> @ExpectedChangedAt
    SET @Status = 1; -- запись отсутствует, перенесена или изменена
ELSE IF @ActualOwnerId IS NULL OR ISNULL(dbo.fn_БухгалтерскийУчет(@ActualOwnerId), 0) <> 1
    OR NOT EXISTS (SELECT 1 FROM fn_ТекущиеРоли()
                   WHERE КодРоли IN (@RoleIdPrimary, @RoleIdSecondary)
                     AND КодЛица IN (0, @ActualOwnerId))
    SET @Status = 2; -- нет права по фактическому владельцу
ELSE IF @КодЛица IS NULL OR ISNULL(dbo.fn_БухгалтерскийУчет(@КодЛица), 0) <> 1
    OR NOT EXISTS (SELECT 1 FROM fn_ТекущиеРоли()
                   WHERE КодРоли IN (@RoleIdPrimary, @RoleIdSecondary)
                     AND КодЛица IN (0, @КодЛица))
    SET @Status = 3; -- нет права по новому владельцу
ELSE IF (@КодДокументаСписания IS NOT NULL AND NOT EXISTS (
            SELECT 1 FROM {1}.[Документы].dbo.vwДокументы WHERE КодДокумента = @КодДокументаСписания))
     OR (@КодДокументаПоступления IS NOT NULL AND NOT EXISTS (
            SELECT 1 FROM {1}.[Документы].dbo.vwДокументы WHERE КодДокумента = @КодДокументаПоступления))
    SET @Status = 4; -- документ недоступен текущему пользователю
ELSE
BEGIN
    UPDATE ОборудованиеБухУчета
    SET КодОборудования = @КодОборудования,                 -- оборудование
        КодЛица = @КодЛица,                                 -- бухгалтерия-владелец
        Материал = @Материал,                               -- материал или основное средство
        КодЛицаАрендатора = @КодЛицаАрендатора,             -- арендатор
        ИнвентарныйНомер = @ИнвентарныйНомер,               -- инвентарный номер
        От = @От,                                           -- поступление
        КодДокументаПоступления = @КодДокументаПоступления, -- документ поступления
        До = @До,                                           -- списание
        КодДокументаСписания = @КодДокументаСписания,       -- документ списания
        Примечания = @Примечания                            -- примечания
    WHERE КодОборудованияБухУчета = @КодОборудованияБухУчета;

    IF @@ROWCOUNT <> 1
        SET @Status = 5;
    ELSE
    BEGIN
        SELECT @EffectiveOwnerId = КодЛица
        FROM ОборудованиеБухУчета WITH (UPDLOCK, HOLDLOCK)
        WHERE КодОборудованияБухУчета = @КодОборудованияБухУчета
          AND КодОборудования = @КодОборудования
          AND КодЛица = @КодЛица;
        IF @EffectiveOwnerId IS NULL SET @Status = 5;
    END;
END;

SELECT @Status AS Status,                                                         -- итог операции
       CASE WHEN @Status = 0 THEN @КодОборудованияБухУчета END AS ConfirmedAccountingId, -- обновлённая запись
       CASE WHEN @Status = 0 THEN @ActualOwnerId END AS OriginalOwnerId,           -- владелец до обновления
       CASE WHEN @Status = 0 THEN @EffectiveOwnerId END AS EffectiveOwnerId;       -- сохранённый владелец
""";

    /// <summary>Удаляет только выбранную последнюю запись и возвращает её ID и фактического владельца.</summary>
    internal const string DELETE_КодОборудования_ОборудованиеБухУчетаEnlisted = """
DECLARE @Status int = 0;
DECLARE @LatestId int = NULL;
DECLARE @ActualOwnerId int = NULL;
DECLARE @Deleted TABLE (AccountingId int NOT NULL, OwnerId int NULL);

SELECT TOP 1
       @LatestId = КодОборудованияБухУчета,
       @ActualOwnerId = КодЛица
FROM ОборудованиеБухУчета WITH (UPDLOCK, HOLDLOCK)
WHERE КодОборудования = @КодОборудования
ORDER BY От DESC, КодОборудованияБухУчета DESC;

IF @LatestId IS NULL
    SET @Status = 1; -- история пуста
ELSE IF @КодОборудованияБухУчета IS NULL OR @LatestId <> @КодОборудованияБухУчета
    SET @Status = 2; -- подтверждённая запись устарела
ELSE IF @ActualOwnerId IS NULL OR ISNULL(dbo.fn_БухгалтерскийУчет(@ActualOwnerId), 0) <> 1
    OR NOT EXISTS (SELECT 1 FROM fn_ТекущиеРоли()
                   WHERE КодРоли IN (@RoleIdPrimary, @RoleIdSecondary)
                     AND КодЛица IN (0, @ActualOwnerId))
    SET @Status = 3; -- нет права у актуального владельца
ELSE
BEGIN
    DELETE ОборудованиеБухУчета
    OUTPUT DELETED.КодОборудованияБухУчета, DELETED.КодЛица INTO @Deleted (AccountingId, OwnerId)
    WHERE КодОборудованияБухУчета = @LatestId
      AND КодОборудования = @КодОборудования;

    IF (SELECT COUNT(*) FROM @Deleted) <> 1
       OR NOT EXISTS (SELECT 1 FROM @Deleted WHERE AccountingId = @LatestId AND OwnerId = @ActualOwnerId)
       OR EXISTS (SELECT 1 FROM ОборудованиеБухУчета WITH (UPDLOCK, HOLDLOCK)
                  WHERE КодОборудованияБухУчета = @LatestId)
        SET @Status = 5;
END;

SELECT @Status AS Status,                               -- итог операции
       CASE WHEN @Status = 0 THEN @LatestId END AS ConfirmedAccountingId, -- точный удалённый ID
       CASE WHEN @Status = 0 THEN @ActualOwnerId END AS OriginalOwnerId,  -- владелец удалённой записи
       CAST(NULL AS int) AS EffectiveOwnerId;           -- после удаления строки нет
""";

    /// <summary>Лица с бухгалтерским учётом. Параметры: Search, LimitPlusOne.</summary>
    public const string SELECT_ЛицаСБухгалтерскимУчетом = @"
SELECT TOP (@LimitPlusOne)
       КодЛица, -- идентификатор лица
       Кличка -- название
FROM ЛицаЗаказчики
WHERE dbo.fn_БухгалтерскийУчет(КодЛица) = 1
  AND (@Search = '' OR Кличка LIKE '%' + @Search + '%')
ORDER BY Кличка";

    /// <summary>Лицо с бухгалтерским учётом по идентификатору. Параметр: Id.</summary>
    public const string SELECT_ЛицоСБухгалтерскимУчетомПоИдентификатору = @"
SELECT КодЛица, -- идентификатор лица
       Кличка -- название
FROM ЛицаЗаказчики
WHERE dbo.fn_БухгалтерскийУчет(КодЛица) = 1
  AND КодЛица = @Id";

    /// <summary>Документы поступления бухгалтерского учёта. Параметры: Search, PersonId, LimitPlusOne.</summary>
    public const string SELECT_ДокументыПоступленияБухУчета = @"
SELECT TOP (@LimitPlusOne)
       D.КодДокумента, -- идентификатор документа
       D.НазваниеДокумента, -- название
       D.НомерДокумента, -- номер
       D.ДатаДокумента -- дата
FROM vwДокументы D
WHERE D.КодТипаДокумента IN (2079, 2145, 2070, 2071)
  AND (@Search = '' OR D.НазваниеДокумента LIKE '%' + @Search + '%' OR D.НомерДокумента LIKE '%' + @Search + '%')
  AND (@PersonId IS NULL OR EXISTS (SELECT 1 FROM dbo.vwЛицаДокументов P
       WHERE P.КодДокумента = D.КодДокумента AND P.КодЛица = @PersonId))
ORDER BY D.ДатаДокумента DESC, D.КодДокумента DESC";

    /// <summary>Документы списания бухгалтерского учёта. Параметры: Search, PersonId, LimitPlusOne.</summary>
    public const string SELECT_ДокументыСписанияБухУчета = @"
SELECT TOP (@LimitPlusOne)
       D.КодДокумента, -- идентификатор документа
       D.НазваниеДокумента, -- название
       D.НомерДокумента, -- номер
       D.ДатаДокумента -- дата
FROM vwДокументы D
INNER JOIN ТипыДокументов DT ON D.КодТипаДокумента = DT.КодТипаДокумента
WHERE (D.КодТипаДокумента IN (2145, 2070)
       OR EXISTS (SELECT 1 FROM ТипыДокументов Parent
                  WHERE Parent.КодТипаДокумента IN (2079, 2338)
                    AND Parent.L <= DT.L AND Parent.R >= DT.R))
  AND (@Search = '' OR D.НазваниеДокумента LIKE '%' + @Search + '%' OR D.НомерДокумента LIKE '%' + @Search + '%')
  AND (@PersonId IS NULL OR EXISTS (SELECT 1 FROM dbo.vwЛицаДокументов P
       WHERE P.КодДокумента = D.КодДокумента AND P.КодЛица = @PersonId))
ORDER BY D.ДатаДокумента DESC, D.КодДокумента DESC";

    /// <summary>Документ бухгалтерского учёта по идентификатору. Параметр: Id.</summary>
    public const string SELECT_ДокументБухУчетаПоИдентификатору = @"
SELECT КодДокумента, -- идентификатор документа
       НазваниеДокумента, -- название
       НомерДокумента, -- номер
       ДатаДокумента -- дата
FROM vwДокументы
WHERE КодДокумента = @Id";

    /// <summary>Основные сведения маршрутизатора. Параметр: EquipmentId.</summary>
    public const string SELECT_Routers_КодОборудования = @"
SELECT КодОборудования, -- оборудование
       СетевоеИмя, -- сетевое имя
       ГолосовойШлюз, -- голосовой шлюз
       OSVersion, -- версия ОС
       ProcRAM, -- объём RAM
       ProcRAMfree, -- свободная RAM
       Flash, -- объём Flash
       FlashFree, -- свободная Flash
       BGP, -- номер BGP
       RouterID, -- идентификатор маршрутизатора
       Description -- описание конфигурации
FROM vwRouters
WHERE КодОборудования = @EquipmentId";

    /// <summary>Инвентаризация маршрутизатора. Параметр: EquipmentId.</summary>
    public const string SELECT_КодОборудования_RouterInventory = @"
SELECT Код, -- идентификатор строки
       КодОборудования, -- оборудование
       СетевоеИмя, -- сетевое имя
       Модуль, -- модуль
       Характеристика -- характеристика
FROM vwRoutersInventory
WHERE КодОборудования = @EquipmentId
ORDER BY Код";

    /// <summary>UPS, подключённые к серверу. Параметр: ServerEquipmentId.</summary>
    public const string SELECT_ID_vwПодключенияUPS = @"
SELECT U.КодОборудованияUPS, -- идентификатор UPS
       U.КодОборудованияСервера, -- исходный сервер связи
       T.ТипОборудования + ' ' + M.МодельОборудования
       + CASE WHEN E.SN <> '' THEN ' SN ' + E.SN ELSE '' END
       + CASE WHEN E.СетевоеИмя <> '' THEN ' ' + E.СетевоеИмя ELSE '' END
       + CASE WHEN M.PN <> '' THEN ' (' + M.PN + ')' ELSE '' END AS НазваниеОборудования -- отображаемое название
FROM vwПодключенияUPS U
INNER JOIN vwОборудование E ON U.КодОборудованияUPS = E.КодОборудования
INNER JOIN МоделиОборудования M ON E.КодМоделиОборудования = M.КодМоделиОборудования
INNER JOIN ТипыОборудования T ON M.КодТипаОборудования = T.КодТипаОборудования
WHERE U.КодОборудованияСервера = @ServerEquipmentId
ORDER BY E.СетевоеИмя, M.МодельОборудования, U.КодОборудованияUPS";

    /// <summary>Серверы выбранного UPS. Параметр: UpsEquipmentId.</summary>
    public const string SELECT_ID_СервераПодключенияUPS = @"
SELECT U.КодОборудованияUPS, -- идентификатор UPS
       U.КодОборудованияСервера, -- идентификатор сервера
       U.НастроеноВыключение, -- настроенное выключение
       T.КодТипаОборудования, -- тип оборудования сервера
       E.СетевоеИмя AS НазваниеСервера, -- настоящее сетевое имя без display fallback
       T.ТипОборудования + ' ' + M.МодельОборудования
       + CASE WHEN E.SN <> '' THEN ' SN ' + E.SN ELSE '' END
       + CASE WHEN E.СетевоеИмя <> '' THEN ' ' + E.СетевоеИмя ELSE '' END
       + CASE WHEN M.PN <> '' THEN ' (' + M.PN + ')' ELSE '' END AS НазваниеОборудования, -- отображаемое название
       ISNULL(CH.ФИО, '') AS ИзменилФИО, -- ФИО изменившего
       U.Изменено -- время изменения UTC
FROM vwПодключенияUPS U
INNER JOIN vwОборудование E ON U.КодОборудованияСервера = E.КодОборудования
INNER JOIN МоделиОборудования M ON E.КодМоделиОборудования = M.КодМоделиОборудования
INNER JOIN ТипыОборудования T ON M.КодТипаОборудования = T.КодТипаОборудования
LEFT JOIN Сотрудники CH ON U.Изменил = CH.КодСотрудника
WHERE U.КодОборудованияUPS = @UpsEquipmentId
ORDER BY НазваниеСервера, НазваниеОборудования";

    /// <summary>Тесты выбранного UPS. Параметр: UpsEquipmentId.</summary>
    public const string SELECT_ID_ТестыПодключенияUPS = @"
SELECT T.КодТестирования, -- идентификатор тестирования
       T.КодОборудованияUPS, -- идентификатор UPS
       T.ДатаТестирования, -- дата тестирования
       T.ВремяБатарейUPS, -- время батарей
       T.СервераПолучившиеОповещение, -- оповещённые серверы
       T.ОшибкиТестирования, -- ошибки
       ISNULL(CH.ФИО, '') AS ИзменилФИО, -- ФИО изменившего
       T.Изменено -- время изменения
FROM vwПодключенияUPSтестирование T
LEFT JOIN Сотрудники CH ON T.Изменил = CH.КодСотрудника
WHERE T.КодОборудованияUPS = @UpsEquipmentId
ORDER BY T.ДатаТестирования DESC";

    /// <summary>Быстрое подключение UPS к серверу.</summary>
    public const string INSERT_СерверПодключенияUPSОборудование = @"
INSERT vwПодключенияUPS (КодОборудованияUPS, КодОборудованияСервера, НастроеноВыключение)
VALUES (@КодОборудованияUPS, @КодОборудованияСервера, 0)";

    /// <summary>Удаление связи UPS и сервера.</summary>
    public const string DELETE_СерверПодключенияUPS = @"
DELETE vwПодключенияUPS
WHERE КодОборудованияUPS = @КодОборудованияUPS
  AND КодОборудованияСервера = @КодОборудованияСервера";

    internal const string INSERT_СерверПодключенияUPSОборудованиеEnlisted = @"
-- При ненулевом статусе вызывающая сторона откатывает транзакцию.
-- Статус 1 означает конфликт связи, 3 означает результат без подтверждения.
DECLARE @Status int = 0;
DECLARE @ConfirmedEquipmentId int = 0;
DECLARE @ExistingLinks bigint;

SELECT @ExistingLinks = COUNT_BIG(*)
FROM vwПодключенияUPS WITH (UPDLOCK, HOLDLOCK)
WHERE КодОборудованияUPS = @КодОборудованияUPS
      AND КодОборудованияСервера = @КодОборудованияСервера;

IF @КодОборудованияUPS <= 0 OR @КодОборудованияСервера <= 0 OR @ExistingLinks <> 0
    SET @Status = 1;
ELSE
BEGIN
    INSERT vwПодключенияUPS (КодОборудованияUPS, КодОборудованияСервера, НастроеноВыключение)
    VALUES (@КодОборудованияUPS, @КодОборудованияСервера, 0);

    IF (SELECT COUNT_BIG(*) FROM vwПодключенияUPS WITH (UPDLOCK, HOLDLOCK)
        WHERE КодОборудованияUPS = @КодОборудованияUPS
      AND КодОборудованияСервера = @КодОборудованияСервера) = 1
        SELECT @ConfirmedEquipmentId = КодОборудованияСервера
        FROM vwПодключенияUPS WITH (UPDLOCK, HOLDLOCK)
        WHERE КодОборудованияUPS = @КодОборудованияUPS
      AND КодОборудованияСервера = @КодОборудованияСервера
          AND НастроеноВыключение = 0;

    IF @ConfirmedEquipmentId = 0 SET @Status = 3;
END;

SELECT @Status AS Status, @ConfirmedEquipmentId AS ConfirmedEquipmentId;";

    internal const string DELETE_СерверПодключенияUPSEnlisted = @"
-- При ненулевом статусе вызывающая сторона откатывает транзакцию.
-- Статус 1 означает конфликт связи, 3 означает результат без подтверждения.
DECLARE @Status int = 0;
DECLARE @ConfirmedEquipmentId int = 0;
DECLARE @ExistingLinks bigint;

SELECT @ExistingLinks = COUNT_BIG(*)
FROM vwПодключенияUPS WITH (UPDLOCK, HOLDLOCK)
WHERE КодОборудованияUPS = @КодОборудованияUPS
      AND КодОборудованияСервера = @КодОборудованияСервера;

IF @КодОборудованияUPS <= 0 OR @КодОборудованияСервера <= 0 OR @ExistingLinks <> 1
    SET @Status = 1;
ELSE
BEGIN
    DELETE vwПодключенияUPS
    WHERE КодОборудованияUPS = @КодОборудованияUPS
      AND КодОборудованияСервера = @КодОборудованияСервера;

    IF NOT EXISTS (SELECT 1 FROM vwПодключенияUPS WITH (UPDLOCK, HOLDLOCK)
                   WHERE КодОборудованияUPS = @КодОборудованияUPS
      AND КодОборудованияСервера = @КодОборудованияСервера)
        SET @ConfirmedEquipmentId = @КодОборудованияСервера;

    IF @ConfirmedEquipmentId = 0 SET @Status = 3;
END;

SELECT @Status AS Status, @ConfirmedEquipmentId AS ConfirmedEquipmentId;";

    /// <summary>Оборудование для связи UPS. Параметры: UpsOnly, LocationId, Search, LimitPlusOne.</summary>
    public const string SELECT_ОборудованиеДляUPS = @"
SELECT TOP (@LimitPlusOne)
       E.КодОборудования, -- идентификатор оборудования
       T.ТипОборудования + ' ' + M.МодельОборудования + ISNULL(' (' + NULLIF(E.SN, '') + ')', '') AS НазваниеОборудования, -- название
       T.КодТипаОборудования, -- тип оборудования
       E.СетевоеИмя AS НазваниеСервера -- сетевое имя сервера
FROM vwОборудование E
INNER JOIN МоделиОборудования M ON E.КодМоделиОборудования = M.КодМоделиОборудования
INNER JOIN ТипыОборудования T ON M.КодТипаОборудования = T.КодТипаОборудования
WHERE E.Списано IS NULL
  AND ((@UpsOnly = 1 AND T.КодТипаОборудования = 53)
       OR (@UpsOnly = 0 AND T.КодТипаОборудования <> 53
           AND T.КодТипаОборудования < 100 AND T.ЕстьХарактеристикиSIM = 0))
  AND (@LocationId IS NULL OR EXISTS (
       SELECT 1
       FROM ОборудованиеРасположение ER
       INNER JOIN vwРасположения ChildLocation ON ChildLocation.КодРасположения = ER.КодРасположения
       INNER JOIN vwРасположения ParentLocation
               ON ParentLocation.L <= ChildLocation.L AND ParentLocation.R >= ChildLocation.R
       WHERE ER.КодОборудования = E.КодОборудования
         AND NOT EXISTS (
             SELECT 1 FROM ОборудованиеРасположение Later
             WHERE Later.КодОборудования = ER.КодОборудования AND Later.От > ER.От)
         AND ParentLocation.Офис = 1
         AND ChildLocation.РабочееМесто <> 4
         AND ParentLocation.КодРасположения IN (
             SELECT Office.КодРасположения
             FROM vwРасположения Office
             INNER JOIN vwРасположения CurrentLocation
                     ON Office.L <= CurrentLocation.L AND Office.R >= CurrentLocation.R
             WHERE CurrentLocation.КодРасположения = @LocationId AND Office.Офис = 1)))
  AND (@Search = '' OR T.ТипОборудования LIKE '%' + @Search + '%'
       OR M.МодельОборудования LIKE '%' + @Search + '%' OR E.SN LIKE '%' + @Search + '%')
ORDER BY T.ТипОборудования, M.МодельОборудования";

    /// <summary>Оборудование для связи UPS по идентификатору. Параметры: Id, UpsOnly.</summary>
    public const string SELECT_ОборудованиеДляUPSПоИдентификатору = @"
SELECT E.КодОборудования, -- идентификатор оборудования
       T.ТипОборудования + ' ' + M.МодельОборудования + ISNULL(' (' + NULLIF(E.SN, '') + ')', '') AS НазваниеОборудования, -- название
       T.КодТипаОборудования, -- тип оборудования
       E.СетевоеИмя AS НазваниеСервера -- сетевое имя сервера
FROM vwОборудование E
INNER JOIN МоделиОборудования M ON E.КодМоделиОборудования = M.КодМоделиОборудования
INNER JOIN ТипыОборудования T ON M.КодТипаОборудования = T.КодТипаОборудования
WHERE E.КодОборудования = @Id
  AND E.Списано IS NULL
  AND ((@UpsOnly = 1 AND T.КодТипаОборудования = 53)
       OR (@UpsOnly = 0 AND T.КодТипаОборудования <> 53
           AND T.КодТипаОборудования < 100 AND T.ЕстьХарактеристикиSIM = 0))";

    /// <summary>Последняя инвентаризация оборудования. Параметр: EquipmentId.</summary>
    public const string SELECT_ID_РеальноеРасположениеОборудования_ПоследнееРасположение = @"
SELECT TOP 1 A.ВремяПроверки, -- время проверки
       A.КодОборудования, -- оборудование
       A.Оборудование, -- название оборудования
       A.КодРасположения, -- фактическое расположение
       ISNULL(L.РасположениеPath1, '') AS РасположениеPath1, -- полный путь расположения
       A.СломаноРемонтуНеПодлежит, -- неремонтопригодность
       A.Примечание, -- примечание
       A.Изменил, -- сотрудник
       ISNULL(CH.ФИО, '') AS ИзменилФИО, -- ФИО сотрудника
       A.Изменено -- время изменения
FROM vwРеальноеРасположениеОборудования A
LEFT JOIN Сотрудники CH ON A.Изменил = CH.КодСотрудника
LEFT JOIN vwРасположения L ON A.КодРасположения = L.КодРасположения
WHERE A.КодОборудования = @EquipmentId
ORDER BY A.ВремяПроверки DESC";

    /// <summary>Состояние подключения рабочей сети. Параметр: EquipmentId.</summary>
    public const string SELECT_ID_ConnectedWorkNet = @"
SELECT Открыто -- счётчик подключений
FROM vwЛокальнаяСетьПрисоединениеРабочейСети
WHERE КодОборудования = @EquipmentId
  AND Открыто <> 0";

    /// <summary>Порты локальной сети, в тексте «Подключено» которых встречается сетевое имя. Параметр: СетевоеИмя.</summary>
    public const string SELECT_NAME_vwЛокальнаяСеть = @"
IF CHARINDEX('\', @СетевоеИмя) > 0
    SET @СетевоеИмя = REVERSE(SUBSTRING(REVERSE(@СетевоеИмя), 1, CHARINDEX('\', REVERSE(@СетевоеИмя)) - 1));

SELECT N.КодЛокальнойСети, -- идентификатор порта
       E.СетевоеИмя, -- сетевое имя оборудования порта
       N.Порт -- номер порта
FROM vwЛокальнаяСеть N
INNER JOIN vwОборудование E ON N.КодОборудования = E.КодОборудования
WHERE (' ' + dbo.fn_SplitWords(N.Подключено) + ' ') LIKE '% ' + @СетевоеИмя + ' %'
   OR (' ' + N.Подключено + ' ') LIKE '% ' + @СетевоеИмя + ' %'
ORDER BY E.СетевоеИмя, N.Порт";

    /// <summary>Подключение рабочей сети.</summary>
    public const string INSERT_Net = @"
INSERT vwЛокальнаяСетьПрисоединениеРабочейСети (КодОборудования)
VALUES (@КодОборудования)";

    /// <summary>Отключение рабочей сети.</summary>
    public const string UPDATE_Net = @"
UPDATE vwЛокальнаяСетьПрисоединениеРабочейСети
SET Открыто = 0
WHERE КодОборудования = @КодОборудования
  AND Открыто > 0";

    /// <summary>Основная запись телефона. Параметр: Id.</summary>
    public const string SELECT_ТелефонДляФормы = @"
SELECT P.КодТелефонногоНомера, -- идентификатор номера
       P.ТелефонныйНомер, -- короткий номер
       P.ПолныйНомер, -- полный номер
       P.КодТипаТелефонныхНомеров, -- тип номера
       P.КодТелефоннойСтанции, -- телефонная станция
       P.ПортАТС, -- порт АТС
       P.ВедомыйОт, -- ведущий номер
       P.ОтображаемыйОт, -- отображаемый номер
       P.КодРозетки, -- розетка
       P.КодСотрудника, -- сотрудник
       P.КодЛицаЗаказчика, -- заказчик
       P.Подключено, -- текст подключения
       P.ОписаниеАТС, -- описание АТС
       P.ОсновнойНомер, -- основной номер сотрудника
       P.СрокВозврата, -- срок возврата
       P.УслугиСвязи, -- услуги связи
       P.ВСправочнике, -- отображение в справочнике
       P.Группа6, -- группа перехвата
       P.БыстрыйНабор, -- переадресация
       P.НомерАвтонабора, -- номер автонабора
       P.Примечания, -- примечания
       P.Изменил, -- изменивший сотрудник
       ISNULL(E.ФИО, '#' + CONVERT(varchar, P.Изменил)) AS ИзменилФИО, -- имя изменившего
       P.Изменено -- время изменения UTC
FROM vwТелефонныеНомераИзменение P
LEFT JOIN Сотрудники E ON E.КодСотрудника = P.Изменил
WHERE P.КодТелефонногоНомера = @Id";

    private const string ROLLBACK_ТелефонКонфликтВерсии = @"
BEGIN
    ROLLBACK TRANSACTION;
    SELECT @VersionConflictStatus; -- запись не изменена, транзакция точно отменена
    RETURN;
END;";

    private const string CHECK_ТелефонИсходнаяВерсия = @"
IF NOT EXISTS (
    SELECT 1
    FROM vwТелефонныеНомераИзменение WITH (UPDLOCK, HOLDLOCK)
    WHERE КодТелефонногоНомера = @Id
      AND Изменено = @ExpectedChangedAt
)";

    /// <summary>Проверяет исходную версию телефона в пакете, владеющем своей транзакцией.</summary>
    public const string CHECK_ТелефонИсходнаяВерсияДляСохранения =
        CHECK_ТелефонИсходнаяВерсия + ROLLBACK_ТелефонКонфликтВерсии;

    private const string RETURN_ТелефонКонфликтВерсии = @"
BEGIN
    SELECT @VersionConflictStatus; -- Откат выполняет владелец транзакции
    RETURN;
END;";

    /// <summary>Проверяет исходную версию телефона внутри транзакции вызывающего кода.</summary>
    public const string CHECK_ТелефонИсходнаяВерсияДляСохраненияEnlisted =
        CHECK_ТелефонИсходнаяВерсия + RETURN_ТелефонКонфликтВерсии;

    /// <summary>Отменяет основной UPDATE и изменения связей, если UPDATE не изменил ровно одну строку.</summary>
    public const string CHECK_ТелефонОбновленаОднаСтрока = @"
IF @@ROWCOUNT <> 1" + ROLLBACK_ТелефонКонфликтВерсии;

    /// <summary>Возвращает конфликт при отсутствии ровно одной изменённой строки без управления транзакцией.</summary>
    public const string CHECK_ТелефонОбновленаОднаСтрокаEnlisted = @"
IF @@ROWCOUNT <> 1" + RETURN_ТелефонКонфликтВерсии;

    /// <summary>Обновление 20 полей телефона. Параметры соответствуют PhoneSaveBuilder.</summary>
    public const string UPDATE_ТелефонДляФормы = @"
UPDATE vwТелефонныеНомераИзменение
SET ТелефонныйНомер = @ТелефонныйНомер, -- короткий номер
    ПолныйНомер = @ПолныйНомер, -- предварительный полный номер
    КодТипаТелефонныхНомеров = @КодТипаТелефонныхНомеров, -- тип номера
    КодТелефоннойСтанции = @КодТелефоннойСтанции, -- станция
    ПортАТС = @ПортАТС, -- порт
    ВедомыйОт = @ВедомыйОт, -- ведущий номер
    ОтображаемыйОт = @ОтображаемыйОт, -- отображаемый номер
    КодРозетки = @КодРозетки, -- розетка
    КодСотрудника = @КодСотрудника, -- сотрудник
    КодЛицаЗаказчика = @КодЛицаЗаказчика, -- заказчик
    Подключено = @Подключено, -- подключение
    ОписаниеАТС = @ОписаниеАТС, -- описание АТС
    ОсновнойНомер = @ОсновнойНомер, -- основной номер
    СрокВозврата = @СрокВозврата, -- срок возврата
    УслугиСвязи = @УслугиСвязи, -- услуги связи
    ВСправочнике = @ВСправочнике, -- справочник
    Группа6 = @Группа6, -- группа перехвата
    БыстрыйНабор = @БыстрыйНабор, -- переадресация
    НомерАвтонабора = @НомерАвтонабора, -- автонабор
    Примечания = @Примечания -- примечания
WHERE КодТелефонногоНомера = @Id";

    /// <summary>Добавление 20 полей телефона с сохранением @@IDENTITY. Параметры соответствуют PhoneSaveBuilder.</summary>
    public const string INSERT_ТелефонДляФормы = @"
INSERT INTO vwТелефонныеНомераИзменение
    (ТелефонныйНомер, ПолныйНомер, КодТипаТелефонныхНомеров, КодТелефоннойСтанции,
     ПортАТС, ВедомыйОт, ОтображаемыйОт, КодРозетки, КодСотрудника, КодЛицаЗаказчика,
     Подключено, ОписаниеАТС, ОсновнойНомер, СрокВозврата, УслугиСвязи, ВСправочнике,
     Группа6, БыстрыйНабор, НомерАвтонабора, Примечания)
VALUES (@ТелефонныйНомер, @ПолныйНомер, @КодТипаТелефонныхНомеров, @КодТелефоннойСтанции,
        @ПортАТС, @ВедомыйОт, @ОтображаемыйОт, @КодРозетки, @КодСотрудника, @КодЛицаЗаказчика,
        @Подключено, @ОписаниеАТС, @ОсновнойНомер, @СрокВозврата, @УслугиСвязи, @ВСправочнике,
        @Группа6, @БыстрыйНабор, @НомерАвтонабора, @Примечания);
SET @PhoneId = CONVERT(int, @@IDENTITY); -- идентификатор новой записи после триггеров представления";

    /// <summary>Члены PBX-группы. Параметр: Id.</summary>
    public const string SELECT_ТелефонЧленыГруппы = @"
SELECT G.КодТелефонногоНомераГруппы, -- идентификатор группы
       G.КодТелефонногоНомераЧленаГруппы, -- идентификатор члена
       P.ПолныйНомер + CASE WHEN P.ПолныйНомер <> P.ТелефонныйНомер THEN ' (' + P.ТелефонныйНомер + ')' ELSE '' END
           + ' ' + CASE WHEN P.ОписаниеАТС = '' THEN P.Подключено ELSE P.ОписаниеАТС END AS Название, -- отображаемое имя
       ISNULL(E.ФИО, '#' + CONVERT(varchar, G.Изменил)) AS Изменил, -- изменивший сотрудник
       G.Изменено -- время изменения
FROM ТелефонныеНомераГруппы G
INNER JOIN vwТелефонныеНомераИзменение P ON P.КодТелефонногоНомера = G.КодТелефонногоНомераЧленаГруппы
LEFT JOIN Сотрудники E ON E.КодСотрудника = G.Изменил
WHERE G.КодТелефонногоНомераГруппы = @Id
ORDER BY Название";

    /// <summary>Группы, в которые входит телефон. Параметр: Id.</summary>
    public const string SELECT_ТелефонВходитВГруппы = @"
SELECT G.КодТелефонногоНомераГруппы, -- идентификатор группы
       P.ПолныйНомер + ' ' + CASE WHEN P.ОписаниеАТС = '' THEN P.Подключено ELSE P.ОписаниеАТС END AS Название -- имя группы
FROM ТелефонныеНомераГруппы G
INNER JOIN vwТелефонныеНомераИзменение P ON P.КодТелефонногоНомера = G.КодТелефонногоНомераГруппы
WHERE G.КодТелефонногоНомераЧленаГруппы = @Id
ORDER BY Название";

    /// <summary>Параллельные вызовы телефона. Параметр: Id.</summary>
    public const string SELECT_ТелефонПараллельныеВызовы = @"
SELECT P.КодТелефонногоНомера, -- исходный номер
       P.НомерТелефонаПараллельногоВызова, -- номер вызова
       P.НеИспользовать, -- признак отключения
       P.ЗадержкаПередВызовом, -- задержка перед вызовом
       P.ЗадержкаСлишкомБыстрогоОтвета, -- задержка быстрого ответа
       ISNULL(E.ФИО, '#' + CONVERT(varchar, P.Изменил)) AS Изменил, -- изменивший сотрудник
       P.Изменено -- время изменения
FROM vwТелефонныеНомераПараллельныеВызовы P
LEFT JOIN Сотрудники E ON E.КодСотрудника = P.Изменил
WHERE P.КодТелефонногоНомера = @Id
ORDER BY P.НомерТелефонаПараллельногоВызова";

    /// <summary>Оборудование телефона с текущим расположением. Параметр: Id.</summary>
    public const string SELECT_ТелефонОборудование = @"
SELECT F.КодОборудования, -- оборудование
       F.КодОборудованияПодключения, -- оборудование подключения
       F.SN, -- серийный номер
       F.МодельОборудования, -- модель
       F.РасположениеPath, -- расположение
       F.КодРасположения, -- идентификатор расположения
       F.ЕстьТелефонныйНомер, -- поддерживаемый тип номера
       F.Основной, -- основной номер на оборудовании
       F.СрокВозврата, -- срок возврата связи
       F.Примечание, -- примечание связи
       F.Изменил, -- изменивший сотрудник
       F.Изменено -- время изменения
FROM dbo.fn_ОборудованиеТелНомера(@Id) F
ORDER BY F.КодОборудованияПодключения, F.МодельОборудования, F.SN";

    /// <summary>Другие номера на связанном оборудовании одним запросом. Параметр: Id.</summary>
    public const string SELECT_ТелефонДругиеНомераОборудования = @"
SELECT L.КодОборудования, -- оборудование
       ISNULL(STUFF((SELECT ', ' + P.ПолныйНомер + CASE WHEN P.ПолныйНомер <> P.ТелефонныйНомер THEN ' (' + P.ТелефонныйНомер + ')' ELSE '' END
                     FROM ТелефонныеНомераОборудование X
                     INNER JOIN vwТелефонныеНомераИзменение P ON P.КодТелефонногоНомера = X.КодТелефонногоНомера
                     WHERE X.КодОборудования = L.КодОборудования AND X.КодТелефонногоНомера <> @Id
                     ORDER BY P.ПолныйНомер FOR XML PATH(''), TYPE).value('.', 'varchar(1000)'), 1, 2, ''), '') AS ДругиеНомера -- прочие номера
FROM ТелефонныеНомераОборудование L
WHERE L.КодТелефонногоНомера = @Id
GROUP BY L.КодОборудования";

    /// <summary>Добавление члена PBX-группы. Параметры: PhoneId, MemberPhoneId.</summary>
    public const string INSERT_ТелефонЧленГруппы = @"
INSERT INTO ТелефонныеНомераГруппы (КодТелефонногоНомераГруппы, КодТелефонногоНомераЧленаГруппы)
VALUES (@PhoneId, @MemberPhoneId) -- группа и новый член";

    /// <summary>Удаление члена PBX-группы. Параметры: PhoneId, MemberPhoneId.</summary>
    public const string DELETE_ТелефонЧленГруппы = @"
DELETE FROM ТелефонныеНомераГруппы
WHERE КодТелефонногоНомераГруппы = @PhoneId AND КодТелефонногоНомераЧленаГруппы = @MemberPhoneId -- точный член группы";

    /// <summary>Добавление связи оборудования. Параметры: PhoneId, EquipmentId, ConnectionEquipmentId, ReturnDate, Notes.</summary>
    public const string INSERT_ТелефонОборудование = @"
INSERT INTO ТелефонныеНомераОборудование
    (КодТелефонногоНомера, КодОборудования, КодОборудованияПодключения, СрокВозврата, Примечание)
VALUES (@PhoneId, @EquipmentId, @ConnectionEquipmentId, @ReturnDate, @Notes) -- связь и её срок возврата";

    /// <summary>Обновление метаданных связи по составному ключу. Параметры: PhoneId, EquipmentId, ConnectionEquipmentId, ReturnDate, Notes.</summary>
    public const string UPDATE_ТелефонОборудование = @"
UPDATE ТелефонныеНомераОборудование
SET СрокВозврата = @ReturnDate, -- новый срок возврата
    Примечание = @Notes -- новое примечание
WHERE КодТелефонногоНомера = @PhoneId AND КодОборудования = @EquipmentId
  AND ((@ConnectionEquipmentId IS NULL AND NULLIF(КодОборудованияПодключения, 0) IS NULL)
       OR NULLIF(КодОборудованияПодключения, 0) = @ConnectionEquipmentId) -- точная пара оборудования и подключения";

    /// <summary>Удаление связи оборудования по составному ключу. Параметры: PhoneId, EquipmentId, ConnectionEquipmentId.</summary>
    public const string DELETE_ТелефонОборудование = @"
DELETE FROM ТелефонныеНомераОборудование
WHERE КодТелефонногоНомера = @PhoneId AND КодОборудования = @EquipmentId
  AND ((@ConnectionEquipmentId IS NULL AND NULLIF(КодОборудованияПодключения, 0) IS NULL)
       OR NULLIF(КодОборудованияПодключения, 0) = @ConnectionEquipmentId) -- точная пара оборудования и подключения";

    /// <summary>Добавление параллельного вызова. Параметры: PhoneId, CallNumber, NotUsed, DelayBeforeCall, DelayTooQuickResponse.</summary>
    public const string INSERT_ТелефонПараллельныйВызов = @"
INSERT INTO vwТелефонныеНомераПараллельныеВызовы
    (КодТелефонногоНомера, НомерТелефонаПараллельногоВызова, НеИспользовать, ЗадержкаПередВызовом, ЗадержкаСлишкомБыстрогоОтвета)
VALUES (@PhoneId, @CallNumber, @NotUsed, @DelayBeforeCall, @DelayTooQuickResponse) -- вызов и две задержки";

    /// <summary>Обновление параллельного вызова. Параметры: PhoneId, CallNumber, NotUsed, DelayBeforeCall, DelayTooQuickResponse.</summary>
    public const string UPDATE_ТелефонПараллельныйВызов = @"
UPDATE vwТелефонныеНомераПараллельныеВызовы
SET НеИспользовать = @NotUsed, -- признак отключения
    ЗадержкаПередВызовом = @DelayBeforeCall, -- первая задержка
    ЗадержкаСлишкомБыстрогоОтвета = @DelayTooQuickResponse -- вторая задержка
WHERE КодТелефонногоНомера = @PhoneId AND НомерТелефонаПараллельногоВызова = @CallNumber";

    /// <summary>Удаление параллельного вызова. Параметры: PhoneId, CallNumber.</summary>
    public const string DELETE_ТелефонПараллельныйВызов = @"
DELETE FROM vwТелефонныеНомераПараллельныеВызовы
WHERE КодТелефонногоНомера = @PhoneId AND НомерТелефонаПараллельногоВызова = @CallNumber";

    /// <summary>Удаление телефона и его связей. Параметр: Id.</summary>
    public const string DELETE_ТелефонДляФормы = @"
DELETE FROM ТелефонныеНомераГруппы WHERE КодТелефонногоНомераГруппы = @Id OR КодТелефонногоНомераЧленаГруппы = @Id; -- членство и состав группы
DELETE FROM ТелефонныеНомераОборудование WHERE КодТелефонногоНомера = @Id; -- связи оборудования
DELETE FROM vwТелефонныеНомераПараллельныеВызовы WHERE КодТелефонногоНомера = @Id; -- параллельные вызовы
DELETE FROM vwТелефонныеНомераИзменение WHERE КодТелефонногоНомера = @Id; -- основная запись";

    /// <summary>Запрет удаления ведущего или отображаемого номера. Параметр: Id.</summary>
    public const string SELECT_ТелефонЗависимыеПриУдалении = @"
SELECT COUNT(*) -- число зависимых номеров
FROM vwТелефонныеНомераИзменение
WHERE ВедомыйОт = @Id OR ОтображаемыйОт = @Id";

    /// <summary>Типы номеров с фильтром по станции. Параметры: StationId, Search, LimitPlusOne.</summary>
    public const string SELECT_ТелефонТипыДляВыбора = @"
SELECT TOP (@LimitPlusOne) T.КодТипаТелефонныхНомеров, -- идентификатор типа
       T.ТипТелефонныхНомеров, -- название типа
       T.ТипТелефонныхНомеровЛат -- латинское имя
FROM ТипыТелефонныхНомеров T
WHERE (@Search = '' OR T.ТипТелефонныхНомеров LIKE '%' + @Search + '%')
  AND (@StationId IS NULL OR EXISTS (
      SELECT 1 FROM vwТелефонныеСтанции S
      WHERE S.КодТелефоннойСтанции = @StationId
        AND ((T.КодТипаТелефонныхНомеров = 1 AND S.Digit = 1)
          OR (T.КодТипаТелефонныхНомеров = 2 AND S.Analog = 1)
          OR (T.КодТипаТелефонныхНомеров = 3 AND S.ISDN = 1)
          OR (T.КодТипаТелефонныхНомеров = 10 AND S.DECT = 1)
          OR (T.КодТипаТелефонныхНомеров = 200 AND S.IP = 1)
          OR T.КодТипаТелефонныхНомеров NOT IN (1, 2, 3, 10, 200))))
ORDER BY T.КодТипаТелефонныхНомеров";

    /// <summary>Тип номера по ID без скрытия несовместимого сохранённого значения. Параметр: Id.</summary>
    public const string SELECT_ТелефонТипПоИдентификатору = @"
SELECT КодТипаТелефонныхНомеров, -- идентификатор типа
       ТипТелефонныхНомеров, -- название типа
       ТипТелефонныхНомеровЛат -- латинское имя
FROM ТипыТелефонныхНомеров
WHERE КодТипаТелефонныхНомеров = @Id";

    /// <summary>Проверка совместимости типа и станции. Параметры: StationId, PhoneTypeId.</summary>
    public const string SELECT_ТелефонТипДоступенНаСтанции = @"
SELECT CASE WHEN EXISTS (
    SELECT 1 FROM ТипыТелефонныхНомеров T
    INNER JOIN vwТелефонныеСтанции S ON S.КодТелефоннойСтанции = @StationId
    WHERE T.КодТипаТелефонныхНомеров = @PhoneTypeId
      AND ((T.КодТипаТелефонныхНомеров = 1 AND S.Digit = 1)
        OR (T.КодТипаТелефонныхНомеров = 2 AND S.Analog = 1)
        OR (T.КодТипаТелефонныхНомеров = 3 AND S.ISDN = 1)
        OR (T.КодТипаТелефонныхНомеров = 10 AND S.DECT = 1)
        OR (T.КодТипаТелефонныхНомеров = 200 AND S.IP = 1)
        OR T.КодТипаТелефонныхНомеров NOT IN (1, 2, 3, 10, 200))) THEN 1 ELSE 0 END -- доступность типа";

    /// <summary>Станции с особыми правилами сортировки legacy. Параметры: Search, LimitPlusOne.</summary>
    public const string SELECT_ТелефонСтанцииДляВыбора = @"
SELECT TOP (@LimitPlusOne) S.КодТелефоннойСтанции, -- идентификатор станции
       S.ТелефоннаяСтанция, -- название станции
       S.КодОборудования, -- оборудование станции
       S.ПараллельныйВызов, -- параллельные вызовы
       S.ОписаниеАТСзаглавными, -- заглавное описание
       S.ВедомыеНомера, -- ведомые номера
       S.ПодменаОтображаемогоАномера, -- отображаемые номера
       S.ПрефиксСтанции, -- префикс полного номера
       S.ПрефиксИспользуется, -- шаблон применения префикса
       S.XorcomName -- имя Xorcom
FROM vwТелефонныеСтанции S
WHERE @Search = '' OR S.ТелефоннаяСтанция LIKE '%' + @Search + '%'
ORDER BY CASE WHEN S.КодТелефоннойСтанции < 0 THEN S.КодТелефоннойСтанции * -1000 ELSE S.КодТелефоннойСтанции END";

    /// <summary>Станция по ID. Параметр: Id.</summary>
    public const string SELECT_ТелефонСтанцияПоИдентификатору = @"
SELECT КодТелефоннойСтанции, -- идентификатор станции
       ТелефоннаяСтанция, -- название станции
       КодОборудования, -- оборудование станции
       ПараллельныйВызов, -- параллельные вызовы
       ОписаниеАТСзаглавными, -- заглавное описание
       ВедомыеНомера, -- ведомые номера
       ПодменаОтображаемогоАномера, -- отображаемые номера
       ПрефиксСтанции, -- префикс полного номера
       ПрефиксИспользуется, -- шаблон применения префикса
       XorcomName -- имя Xorcom
FROM vwТелефонныеСтанции
WHERE КодТелефоннойСтанции = @Id";

    /// <summary>Телефонные номера для PBX-группы. Параметры: StationId, Search, LimitPlusOne и исключённые ID.</summary>
    public const string SELECT_ТелефонЧленыГруппыДляВыбора = @"
SELECT TOP (@LimitPlusOne) P.КодТелефонногоНомера, -- идентификатор номера
       ISNULL(P.ПолныйНомер + CASE WHEN P.ПолныйНомер <> P.ТелефонныйНомер THEN '[' + P.ТелефонныйНомер + ']' ELSE '' END + ' '
            + ISNULL(E.ФИО + ISNULL(' (' + NULLIF(P.Подключено, '') + ')', ''), P.Подключено), '#' + CONVERT(varchar, P.КодТелефонногоНомера)) AS Телефон, -- имя
       P.ТелефонныйНомер, -- короткий номер
       P.ПолныйНомер, -- полный номер
       P.КодТелефоннойСтанции -- станция
FROM vwТелефонныеНомераИзменение P
LEFT JOIN Сотрудники E ON E.КодСотрудника = P.КодСотрудника
WHERE P.КодТелефоннойСтанции = @StationId
  AND (@Search = '' OR P.ТелефонныйНомер LIKE '%' + @Search + '%' OR P.ПолныйНомер LIKE '%' + @Search + '%'
       OR P.Подключено LIKE '%' + @Search + '%' OR E.ФИО LIKE '%' + @Search + '%')
ORDER BY Телефон";

    /// <summary>Возможные ведущие номера. Параметры: StationId, Search, LimitPlusOne и исключённые ID.</summary>
    public const string SELECT_ТелефонВедущиеДляВыбора = @"
SELECT TOP (@LimitPlusOne) P.КодТелефонногоНомера, -- идентификатор номера
       ISNULL(P.ПолныйНомер + CASE WHEN P.ПолныйНомер <> P.ТелефонныйНомер THEN '[' + P.ТелефонныйНомер + ']' ELSE '' END + ' '
            + ISNULL(E.ФИО + ISNULL(' (' + NULLIF(P.Подключено, '') + ')', ''), P.Подключено), '#' + CONVERT(varchar, P.КодТелефонногоНомера)) AS Телефон, -- имя
       P.ТелефонныйНомер, -- короткий номер
       P.ПолныйНомер, -- полный номер
       P.КодТелефоннойСтанции -- станция
FROM vwТелефонныеНомераИзменение P
LEFT JOIN Сотрудники E ON E.КодСотрудника = P.КодСотрудника
WHERE P.КодТелефоннойСтанции = @StationId AND P.ВедомыйОт IS NULL
  AND (@Search = '' OR P.ТелефонныйНомер LIKE '%' + @Search + '%' OR P.ПолныйНомер LIKE '%' + @Search + '%'
       OR P.Подключено LIKE '%' + @Search + '%' OR E.ФИО LIKE '%' + @Search + '%')
ORDER BY Телефон";

    /// <summary>Возможные отображаемые номера. Параметры: StationId, Search, LimitPlusOne и исключённые ID.</summary>
    public const string SELECT_ТелефонОтображаемыеДляВыбора = @"
SELECT TOP (@LimitPlusOne) P.КодТелефонногоНомера, -- идентификатор номера
       ISNULL(P.ПолныйНомер + CASE WHEN P.ПолныйНомер <> P.ТелефонныйНомер THEN '[' + P.ТелефонныйНомер + ']' ELSE '' END + ' '
            + ISNULL(E.ФИО + ISNULL(' (' + NULLIF(P.Подключено, '') + ')', ''), P.Подключено), '#' + CONVERT(varchar, P.КодТелефонногоНомера)) AS Телефон, -- имя
       P.ТелефонныйНомер, -- короткий номер
       P.ПолныйНомер, -- полный номер
       P.КодТелефоннойСтанции -- станция
FROM vwТелефонныеНомераИзменение P
LEFT JOIN Сотрудники E ON E.КодСотрудника = P.КодСотрудника
WHERE P.КодТелефоннойСтанции = @StationId AND P.ВедомыйОт IS NULL AND P.ОтображаемыйОт IS NULL
  AND (@Search = '' OR P.ТелефонныйНомер LIKE '%' + @Search + '%' OR P.ПолныйНомер LIKE '%' + @Search + '%'
       OR P.Подключено LIKE '%' + @Search + '%' OR E.ФИО LIKE '%' + @Search + '%')
ORDER BY Телефон";

    /// <summary>Телефон по ID для справочного выбора. Параметр: Id.</summary>
    public const string SELECT_ТелефонСправочныйПоИдентификатору = @"
SELECT P.КодТелефонногоНомера, -- идентификатор номера
       ISNULL(P.ПолныйНомер + CASE WHEN P.ПолныйНомер <> P.ТелефонныйНомер THEN '[' + P.ТелефонныйНомер + ']' ELSE '' END + ' '
            + ISNULL(E.ФИО + ISNULL(' (' + NULLIF(P.Подключено, '') + ')', ''), P.Подключено), '#' + CONVERT(varchar, P.КодТелефонногоНомера)) AS Телефон, -- имя
       P.ТелефонныйНомер, -- короткий номер
       P.ПолныйНомер, -- полный номер
       P.КодТелефоннойСтанции -- станция
FROM vwТелефонныеНомераИзменение P
LEFT JOIN Сотрудники E ON E.КодСотрудника = P.КодСотрудника
WHERE P.КодТелефонногоНомера = @Id";

    /// <summary>Общий источник допустимого оборудования для телефонного номера.</summary>
    public const string PhoneEquipmentCandidateSource = "dbo.fn_ОборудованиеДляТелНомера(@PhoneTypeId, @StationId, @SocketId, @EmployeeId, @PhoneId)";

    /// <summary>Полная проекция функции Finder с ограничением видимости оборудования.</summary>
    public const string SELECT_FinderEquipment = """
        SELECT F.КодОборудования AS EquipmentId,F.SN AS SerialNumber,F.МодельОборудования AS Model,
               F.РасположениеPath AS LocationPath,F.КодОборудованияПодключения AS ConnectionEquipmentId
        FROM
        """ + " " + PhoneEquipmentCandidateSource + """
         F
        JOIN dbo.vwОборудование E ON E.КодОборудования=F.КодОборудования
        WHERE 1=1
        """;

    /// <summary>Оборудование, доступное номеру. Параметры функции, Search, LimitPlusOne и исключённое оборудование.</summary>
    public const string SELECT_ТелефонОборудованиеДляВыбора = @"
SELECT TOP (@LimitPlusOne) F.КодОборудования, -- оборудование
       F.КодОборудованияПодключения, -- оборудование подключения
       F.МодельОборудования, -- модель
       F.SN, -- серийный номер
       F.РасположениеPath, -- расположение
       ISNULL(R.КодРасположения, 0) AS КодРасположения, -- идентификатор расположения
       T.ЕстьТелефонныйНомер, -- поддерживаемый тип номера
       '[#' + CONVERT(varchar, F.КодОборудования) + '] ' + F.МодельОборудования + '; ' + F.РасположениеPath
           + '; SN: ' + F.SN + ISNULL('; оборудование подключения: ' + CONVERT(varchar, F.КодОборудованияПодключения), '') AS Название -- имя
FROM " + PhoneEquipmentCandidateSource + @" F
INNER JOIN vwОборудование E ON E.КодОборудования = F.КодОборудования
INNER JOIN МоделиОборудования M ON M.КодМоделиОборудования = E.КодМоделиОборудования
INNER JOIN ТипыОборудования T ON T.КодТипаОборудования = M.КодТипаОборудования
LEFT JOIN ОборудованиеРасположение R ON R.КодОборудования = F.КодОборудования
    AND NOT EXISTS (SELECT 1 FROM ОборудованиеРасположение X WHERE X.КодОборудования = R.КодОборудования AND X.От > R.От)
WHERE (@Search = '' OR F.МодельОборудования LIKE '%' + @Search + '%' OR F.SN LIKE '%' + @Search + '%'
   OR F.РасположениеPath LIKE '%' + @Search + '%')
ORDER BY Название";

    /// <summary>Оборудование по составному ключу для восстановления выбора. Параметры: EquipmentId, ConnectionEquipmentId.</summary>
    public const string SELECT_ТелефонОборудованиеПоИдентификатору = @"
SELECT E.КодОборудования, -- оборудование
       @ConnectionEquipmentId AS КодОборудованияПодключения, -- оборудование подключения
       M.МодельОборудования, -- модель
       E.SN, -- серийный номер
       ISNULL(L.РасположениеPath0, '') AS РасположениеPath, -- расположение
       ISNULL(R.КодРасположения, 0) AS КодРасположения, -- идентификатор расположения
       T.ЕстьТелефонныйНомер, -- поддерживаемый тип номера
       '[#' + CONVERT(varchar, E.КодОборудования) + '] ' + M.МодельОборудования + '; SN: ' + E.SN AS Название -- имя
FROM vwОборудование E
INNER JOIN МоделиОборудования M ON M.КодМоделиОборудования = E.КодМоделиОборудования
INNER JOIN ТипыОборудования T ON T.КодТипаОборудования = M.КодТипаОборудования
LEFT JOIN ОборудованиеРасположение R ON R.КодОборудования = E.КодОборудования
    AND NOT EXISTS (SELECT 1 FROM ОборудованиеРасположение X WHERE X.КодОборудования = R.КодОборудования AND X.От > R.От)
LEFT JOIN vwРасположения L ON L.КодРасположения = R.КодРасположения
WHERE E.КодОборудования = @EquipmentId";

    /// <summary>Текущий офис станции для fail-closed поиска розеток. Параметр: StationId.</summary>
    public const string SELECT_ТелефонОфисСтанции = @"
SELECT TOP 1 O.КодРасположения -- офис станции
FROM vwТелефонныеСтанции S
INNER JOIN ОборудованиеРасположение R ON R.КодОборудования = S.КодОборудования
INNER JOIN vwРасположения L ON L.КодРасположения = R.КодРасположения
INNER JOIN vwРасположения O ON O.Офис = 1 AND L.L >= O.L AND L.R <= O.R
WHERE S.КодТелефоннойСтанции = @StationId
  AND NOT EXISTS (SELECT 1 FROM ОборудованиеРасположение X WHERE X.КодОборудования = R.КодОборудования AND X.От > R.От)";

    /// <summary>Свободные розетки в офисе станции. Параметры: OfficeLocationId, SocketId, Search, LimitPlusOne.</summary>
    public const string SELECT_ТелефонРозеткиВОфисе = @"
SELECT TOP (@LimitPlusOne) S.КодРозетки, -- идентификатор розетки
       S.Розетка AS Название -- название розетки
FROM vwРозетки S
WHERE S.Работает = 1
  AND (S.КодРозетки = @SocketId OR (NOT EXISTS (SELECT 1 FROM vwТелефонныеНомераИзменение P WHERE P.КодРозетки = S.КодРозетки)
       AND NOT EXISTS (SELECT 1 FROM vwЛокальнаяСеть N WHERE N.КодРозетки = S.КодРозетки)))
  AND EXISTS (SELECT 1 FROM vwРасположения O INNER JOIN vwРасположения L ON L.L >= O.L AND L.R <= O.R
              WHERE O.КодРасположения = @OfficeLocationId AND L.КодРасположения = S.КодРасположения)
  AND EXISTS (SELECT 1 FROM vwРасположения O INNER JOIN vwРасположения L ON L.L >= O.L AND L.R <= O.R
              WHERE O.Офис = 1 AND L.КодРасположения = S.КодРасположения)
  AND (@Search = '' OR S.Розетка LIKE '%' + @Search + '%')
ORDER BY Название";

    /// <summary>Свободные розетки на расположениях оборудования. Параметры: SocketId, Search, LimitPlusOne и LocationIds.</summary>
    public const string SELECT_ТелефонРозеткиОборудования = @"
SELECT TOP (@LimitPlusOne) S.КодРозетки, -- идентификатор розетки
       S.Розетка AS Название -- название розетки
FROM vwРозетки S
WHERE S.Работает = 1
  AND (S.КодРозетки = @SocketId OR (NOT EXISTS (SELECT 1 FROM vwТелефонныеНомераИзменение P WHERE P.КодРозетки = S.КодРозетки)
       AND NOT EXISTS (SELECT 1 FROM vwЛокальнаяСеть N WHERE N.КодРозетки = S.КодРозетки)))
  AND (@Search = '' OR S.Розетка LIKE '%' + @Search + '%')";

    /// <summary>Розетка по ID. Параметр: Id.</summary>
    public const string SELECT_ТелефонРозеткаПоИдентификатору = @"
SELECT КодРозетки, -- идентификатор розетки
       Розетка AS Название -- название розетки
FROM vwРозетки
WHERE КодРозетки = @Id";

    /// <summary>Лица-заказчики. Параметры: Search, LimitPlusOne.</summary>
    public const string SELECT_ТелефонЗаказчикиДляВыбора = @"
SELECT TOP (@LimitPlusOne) КодЛица, -- идентификатор заказчика
       Кличка -- отображаемое имя
FROM ЛицаЗаказчики
WHERE @Search = '' OR Кличка LIKE '%' + @Search + '%'
ORDER BY Кличка";

    /// <summary>Заказчик по ID. Параметр: Id.</summary>
    public const string SELECT_ТелефонЗаказчикПоИдентификатору = @"
SELECT КодЛица, -- идентификатор заказчика
       Кличка -- отображаемое имя
FROM ЛицаЗаказчики
WHERE КодЛица = @Id";

    /// <summary>Сотрудники для формы телефона. Параметры: Search, LimitPlusOne.</summary>
    public const string SELECT_ТелефонСотрудникиДляВыбора = @"
SELECT TOP (@LimitPlusOne) КодСотрудника, -- идентификатор сотрудника
       Сотрудник, -- отображаемое имя
       Employee -- английское имя
FROM Сотрудники
WHERE Состояние = 0 AND (@Search = '' OR Сотрудник LIKE '%' + @Search + '%' OR Employee LIKE '%' + @Search + '%')
ORDER BY Сотрудник";

    /// <summary>Организация сотрудника для подстановки заказчика. Параметр: EmployeeId.</summary>
    public const string SELECT_ТелефонОрганизацияСотрудника = @"
SELECT КодЛицаЗаказчика -- организация сотрудника, как Employee.OrganizationId в legacy
FROM Сотрудники
WHERE КодСотрудника = @EmployeeId";

    /// <summary>Английское имя и транслитерация сотрудника для описания АТС. Параметр: EmployeeId.</summary>
    public const string SELECT_ТелефонОписаниеАТССотрудника = @"
SELECT CASE WHEN NULLIF(LTRIM(RTRIM(Employee)), '') IS NOT NULL THEN LTRIM(RTRIM(Employee))
            ELSE dbo.fn_TransLit(Сотрудник) END AS ОписаниеАТС -- английское имя или подтверждённая транслитерация
FROM Сотрудники
WHERE КодСотрудника = @EmployeeId";

    /// <summary>Основной номер сотрудника. Параметр: EmployeeId.</summary>
    public const string SELECT_ТелефонОсновнойНомерСотрудника = @"
SELECT TOP 1 P.КодТелефонногоНомера, -- идентификатор номера
       P.ТелефонныйНомер -- короткий номер
FROM vwТелефонныеНомераИзменение P
WHERE P.КодСотрудника = @EmployeeId AND P.ОсновнойНомер <> 0";

    /// <summary>Признак портов для типа и станции. Параметры: StationId, PhoneTypeId.</summary>
    public const string SELECT_ТелефонСуществуютПорты = @"
SELECT CASE WHEN EXISTS (SELECT 1 FROM ТелефонныеСтанцииПорты
                         WHERE КодТелефоннойСтанции = @StationId AND КодТипаТелефонныхНомеров = @PhoneTypeId)
            THEN 1 ELSE 0 END -- наличие портов";

    /// <summary>Свободные порты с включением текущего. Параметры: StationId, PhoneTypeId, PhoneId.</summary>
    public const string SELECT_ТелефонСвободныеПорты = @"
SELECT P.ПортАТС -- порт АТС
FROM ТелефонныеСтанцииПорты P
WHERE P.КодТелефоннойСтанции = @StationId AND P.КодТипаТелефонныхНомеров = @PhoneTypeId
  AND NOT EXISTS (SELECT 1 FROM vwТелефонныеНомераИзменение X
                  WHERE X.КодТелефоннойСтанции = P.КодТелефоннойСтанции
                    AND X.КодТипаТелефонныхНомеров = P.КодТипаТелефонныхНомеров
                    AND X.ПортАТС = P.ПортАТС AND X.КодТелефонногоНомера <> @PhoneId)
UNION
SELECT P.ПортАТС -- собственный текущий порт
FROM vwТелефонныеНомераИзменение P
WHERE P.КодТелефоннойСтанции = @StationId AND P.КодТипаТелефонныхНомеров = @PhoneTypeId
  AND P.КодТелефонногоНомера = @PhoneId AND LEN(P.ПортАТС) > 0
ORDER BY ПортАТС";

    /// <summary>Доступность автонабора по белому списку латинских имён типов. Параметры: StationId, PhoneTypeId.</summary>
    public const string SELECT_ТелефонАвтонаборДоступен = @"
DECLARE @ColumnName sysname = CASE @PhoneTypeId WHEN 1 THEN 'DigitHot' WHEN 2 THEN 'AnalogHot'
                                 WHEN 3 THEN 'ISDNHot' WHEN 10 THEN 'DECTHot' WHEN 200 THEN 'IPHot' ELSE NULL END;
DECLARE @Result int = 0;
IF @ColumnName IS NOT NULL AND COL_LENGTH('vwТелефонныеСтанции', @ColumnName) IS NOT NULL
BEGIN
    DECLARE @Sql nvarchar(max) = N'SELECT @Result = CASE WHEN EXISTS (SELECT 1 FROM vwТелефонныеСтанции WHERE КодТелефоннойСтанции = @StationId AND '
        + QUOTENAME(@ColumnName) + N' = 1) THEN 1 ELSE 0 END';
    EXEC sp_executesql @Sql, N'@StationId int, @Result int OUTPUT', @StationId = @StationId, @Result = @Result OUTPUT;
END;
SELECT @Result -- доступность автонабора";

    /// <summary>Дубликат короткого номера на станции. Параметры: Id, Number, StationId.</summary>
    public const string SELECT_ТелефонДубликатНаСтанции = @"
SELECT TOP 1 КодТелефонногоНомера -- существующий номер
FROM vwТелефонныеНомераИзменение
WHERE КодТелефоннойСтанции = @StationId AND ТелефонныйНомер = @Number AND КодТелефонногоНомера <> @Id";

    /// <summary>Полный номер по авторитетным данным станции и зависимых номеров. Параметры: Number, StationId, DrivenById, DisplayedFromId.</summary>
    public const string SELECT_ТелефонАвторитетныйПолныйНомер = @"
SELECT CASE WHEN NULLIF(Displayed.ПолныйНомер, '') IS NOT NULL THEN Displayed.ПолныйНомер
            WHEN NULLIF(Driven.ПолныйНомер, '') IS NOT NULL THEN Driven.ПолныйНомер
            ELSE CASE WHEN NULLIF(S.ПрефиксИспользуется, '') IS NOT NULL
                           AND @Number LIKE REPLACE(S.ПрефиксИспользуется, '%', '') + '%'
                      THEN S.ПрефиксСтанции ELSE '' END + @Number END -- приоритет отображаемого, ведущего и префикса
FROM vwТелефонныеСтанции S
LEFT JOIN vwТелефонныеНомераИзменение Displayed ON Displayed.КодТелефонногоНомера = @DisplayedFromId
LEFT JOIN vwТелефонныеНомераИзменение Driven ON Driven.КодТелефонногоНомера = @DrivenById
WHERE S.КодТелефоннойСтанции = @StationId";

    /// <summary>Дубликат независимого полного номера. Параметры: Id, FullNumber.</summary>
    public const string SELECT_ТелефонДубликатПолногоНомера = @"
SELECT COUNT(*) -- число дубликатов
FROM vwТелефонныеНомераИзменение
WHERE ВедомыйОт IS NULL AND ОтображаемыйОт IS NULL AND ПолныйНомер = @FullNumber AND КодТелефонногоНомера <> @Id";

    /// <summary>Пересечения полных номеров с экранированным LIKE. Параметры: Id, FullNumberEscaped.</summary>
    public const string SELECT_ТелефонПересеченияПолногоНомера = @"
SELECT COUNT(*) -- число пересечений в обе стороны
FROM vwТелефонныеНомераИзменение P
WHERE P.КодТелефонногоНомера <> @Id
  AND (P.ПолныйНомер LIKE @FullNumberEscaped + '_%' ESCAPE '\' OR @FullNumberEscaped LIKE P.ПолныйНомер + '_%' ESCAPE '\')";

    /// <summary>Проверка выбранного порта среди доступных. Параметры: StationId, PhoneTypeId, PhoneId, AtsPort.</summary>
    public const string SELECT_ТелефонПортДоступен = @"
SELECT CASE WHEN EXISTS (
    SELECT 1 FROM ТелефонныеСтанцииПорты P
    WHERE P.КодТелефоннойСтанции = @StationId AND P.КодТипаТелефонныхНомеров = @PhoneTypeId AND P.ПортАТС = @AtsPort
      AND NOT EXISTS (SELECT 1 FROM vwТелефонныеНомераИзменение X
                      WHERE X.КодТелефоннойСтанции = P.КодТелефоннойСтанции
                        AND X.КодТипаТелефонныхНомеров = P.КодТипаТелефонныхНомеров
                        AND X.ПортАТС = P.ПортАТС AND X.КодТелефонногоНомера <> @PhoneId))
   OR EXISTS (SELECT 1 FROM vwТелефонныеНомераИзменение P
              WHERE P.КодТелефонногоНомера = @PhoneId AND P.КодТелефоннойСтанции = @StationId
                AND P.КодТипаТелефонныхНомеров = @PhoneTypeId AND P.ПортАТС = @AtsPort)
   THEN 1 ELSE 0 END -- доступность порта";

    /// <summary>Проверка ссылок ведущего/отображаемого номера на цикл и допустимую станцию. Параметры: Id, StationId, DrivenById, DisplayedFromId.</summary>
    public const string SELECT_ТелефонНедопустимыеЗависимости = @"
;WITH DependencyTree AS (
    SELECT P.КодТелефонногоНомера, P.КодТелефоннойСтанции, P.ВедомыйОт, P.ОтображаемыйОт, 0 AS Depth
    FROM vwТелефонныеНомераИзменение P
    WHERE P.КодТелефонногоНомера = @DrivenById OR P.КодТелефонногоНомера = @DisplayedFromId
    UNION ALL
    SELECT P.КодТелефонногоНомера, P.КодТелефоннойСтанции, P.ВедомыйОт, P.ОтображаемыйОт, D.Depth + 1
    FROM vwТелефонныеНомераИзменение P
    INNER JOIN DependencyTree D ON P.КодТелефонногоНомера = D.ВедомыйОт OR P.КодТелефонногоНомера = D.ОтображаемыйОт
    WHERE D.Depth < 20)
SELECT (SELECT COUNT(*) FROM DependencyTree D
        WHERE D.КодТелефонногоНомера = @Id OR D.КодТелефоннойСтанции <> @StationId OR D.Depth >= 20
           OR D.Depth = 0 AND @DrivenById IS NOT NULL AND D.КодТелефонногоНомера = @DrivenById AND D.ВедомыйОт IS NOT NULL
           OR D.Depth = 0 AND @DisplayedFromId IS NOT NULL AND D.КодТелефонногоНомера = @DisplayedFromId
              AND (D.ВедомыйОт IS NOT NULL OR D.ОтображаемыйОт IS NOT NULL))
     + CASE WHEN @DrivenById IS NOT NULL AND NOT EXISTS (SELECT 1 FROM vwТелефонныеНомераИзменение WHERE КодТелефонногоНомера = @DrivenById)
            THEN 1 ELSE 0 END
     + CASE WHEN @DisplayedFromId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM vwТелефонныеНомераИзменение WHERE КодТелефонногоНомера = @DisplayedFromId)
            THEN 1 ELSE 0 END -- самоссылка, цикл, другая станция или отсутствующая зависимость";

    /// <summary>Предупреждения о работодателях сотрудника. Параметр: EmployeeId.</summary>
    public const string SELECT_ТелефонРаботодателиСотрудника = @"
SELECT DISTINCT D.КодЛица, -- идентификатор работодателя
       P.Кличка AS Работодатель -- название работодателя
FROM vwДолжности D
INNER JOIN ЛицаЗаказчики P ON P.КодЛица = D.КодЛица
WHERE D.КодСотрудника = @EmployeeId";

    /// <summary>Предупреждения о сотрудниках, которым выдан номер переадресации. Параметры: Id, EmployeeId, QuickCall.</summary>
    public const string SELECT_ТелефонПереадресацияДругогоСотрудника = @"
SELECT DISTINCT E.Сотрудник -- сотрудник с тем же номером
FROM vwТелефонныеНомераИзменение P
INNER JOIN Сотрудники E ON E.КодСотрудника = P.КодСотрудника
WHERE P.КодТелефонногоНомера <> @Id AND P.КодСотрудника <> @EmployeeId
  AND @QuickCall IN (P.ПолныйНомер, P.ТелефонныйНомер)";

    /// <summary>Признак участия номера в чужих параллельных вызовах. Параметр: CallNumber.</summary>
    public const string SELECT_ТелефонУчастникПараллельногоВызова = @"
SELECT COUNT(*) -- число исходных номеров
FROM vwТелефонныеНомераПараллельныеВызовы
WHERE НомерТелефонаПараллельногоВызова = @CallNumber";

    /// <summary>Признак группы посменной работы сотрудника. Параметр: EmployeeId.</summary>
    public const string SELECT_ТелефонСотрудникГрупповойРаботы = @"
SELECT CASE WHEN КодЛица IS NULL AND Состояние = 0 THEN 1 ELSE 0 END -- группа посменной работы
FROM Сотрудники
WHERE КодСотрудника = @EmployeeId";

    /// <summary>Другие заказчики SIM для короткого мобильного номера. Параметры: QuickCall, CustomerId.</summary>
    public const string SELECT_ТелефонЗаказчикиКороткогоМобильного = @"
SELECT DISTINCT P.Кличка AS ЗаказчикSimКарты -- заказчик договора связи
FROM vwSIMКарты S
INNER JOIN ДоговорыСвязи D ON S.КодДоговора = D.КодДокумента
INNER JOIN ЛицаЗаказчики P ON D.КодЛицаЗаказчика = P.КодЛица
WHERE '+' + S.НомерТелефона = @QuickCall
  AND EXISTS (SELECT 1 FROM vwОборудование E WHERE E.КодОборудования = S.КодОборудования AND E.Списано IS NULL)
  AND D.КодЛицаЗаказчика <> @CustomerId";

    /// <summary>Другие допустимые заказчики на расположении станции. Параметры: CustomerId, StationId, PhoneTypeId, DrivenById, DisplayedFromId, FullNumber.</summary>
    public const string SELECT_ТелефонЗаказчикиНаРасположенииСтанции = @"
DECLARE @КодРасположения int;
DECLARE @Лица TABLE(КодЛица int, Кличка varchar(50));
SET @КодРасположения = (
    SELECT R.КодРасположения
    FROM ОборудованиеРасположение R
    INNER JOIN vwТелефонныеСтанции S ON R.КодОборудования = S.КодОборудования
    WHERE S.КодТелефоннойСтанции = @StationId
      AND NOT EXISTS (SELECT 1 FROM ОборудованиеРасположение X WHERE X.КодОборудования = R.КодОборудования AND X.От > R.От)
      AND @PhoneTypeId NOT IN (0, 100, 101) AND S.ГолосовойШлюз = '' AND S.КодТелефоннойСтанции BETWEEN 1 AND 399
      AND @DisplayedFromId IS NULL AND @DrivenById IS NULL
      AND @FullNumber NOT LIKE '2149[12]%' AND @FullNumber NOT LIKE '339493%');
IF @КодРасположения IS NOT NULL
BEGIN
    INSERT @Лица
    SELECT P.КодЛица, P.Кличка
    FROM vwРасположенияЛиц RL
    INNER JOIN ЛицаЗаказчики P ON RL.КодЛица = P.КодЛица
    INNER JOIN vwРасположения O ON RL.КодРасположения = O.КодРасположения
    INNER JOIN vwРасположения R ON O.L <= R.L AND O.R >= R.R
    WHERE R.КодРасположения = @КодРасположения;
END;
IF EXISTS (SELECT 1 FROM @Лица WHERE КодЛица = @CustomerId)
    DELETE FROM @Лица; -- выбранный заказчик допустим: предупреждение не требуется
SELECT КодЛица, -- идентификатор допустимого заказчика
       Кличка -- название заказчика
FROM @Лица ORDER BY Кличка";

    /// <summary>Член группы на другой или отсутствующей станции. Параметры: MemberPhoneId, StationId.</summary>
    public const string SELECT_ТелефонЧленГруппыНедопустим = @"
SELECT COUNT(*) -- ноль означает допустимого члена группы
FROM (SELECT @MemberPhoneId AS КодТелефонногоНомера) M
LEFT JOIN vwТелефонныеНомераИзменение P ON P.КодТелефонногоНомера = M.КодТелефонногоНомера
WHERE P.КодТелефонногоНомера IS NULL OR P.КодТелефоннойСтанции <> @StationId";

    /// <summary>Допустимость составной связи оборудования с сохранением существующей. Параметры функции и EquipmentId, ConnectionEquipmentId.</summary>
    public const string SELECT_ТелефонОборудованиеДопустимо = @"
SELECT CASE WHEN EXISTS (
    SELECT 1 FROM dbo.fn_ОборудованиеДляТелНомера(@PhoneTypeId, @StationId, @SocketId, @EmployeeId, @PhoneId) F
    WHERE F.КодОборудования = @EquipmentId
      AND ((@ConnectionEquipmentId IS NULL AND NULLIF(F.КодОборудованияПодключения, 0) IS NULL)
           OR NULLIF(F.КодОборудованияПодключения, 0) = @ConnectionEquipmentId))
   OR EXISTS (SELECT 1 FROM ТелефонныеНомераОборудование L
              WHERE L.КодТелефонногоНомера = @PhoneId AND L.КодОборудования = @EquipmentId
                AND ((@ConnectionEquipmentId IS NULL AND NULLIF(L.КодОборудованияПодключения, 0) IS NULL)
                     OR NULLIF(L.КодОборудованияПодключения, 0) = @ConnectionEquipmentId))
   THEN 1 ELSE 0 END -- доступная новая либо уже существующая связь";

    /// <summary>Допустимость розетки в дереве офиса станции. Собственная связь освобождается только от проверки занятости. Параметры: SocketId, StationId, PhoneId.</summary>
    public const string SELECT_ТелефонРозеткаДопустимаВОфисе = @"
SELECT CASE WHEN EXISTS (
    SELECT 1 FROM vwРозетки S
    WHERE S.КодРозетки = @SocketId
      AND S.Работает = 1
      AND (EXISTS (SELECT 1 FROM vwТелефонныеНомераИзменение P WHERE P.КодТелефонногоНомера = @PhoneId AND P.КодРозетки = @SocketId)
           OR (NOT EXISTS (SELECT 1 FROM vwТелефонныеНомераИзменение P WHERE P.КодРозетки = S.КодРозетки)
               AND NOT EXISTS (SELECT 1 FROM vwЛокальнаяСеть N WHERE N.КодРозетки = S.КодРозетки)))
      AND EXISTS (SELECT 1 FROM vwТелефонныеСтанции ST
                  INNER JOIN ОборудованиеРасположение R ON R.КодОборудования = ST.КодОборудования
                  INNER JOIN vwРасположения SL ON SL.КодРасположения = R.КодРасположения
                  INNER JOIN vwРасположения O ON O.Офис = 1 AND SL.L >= O.L AND SL.R <= O.R
                  INNER JOIN vwРасположения L ON L.L >= O.L AND L.R <= O.R
                  WHERE ST.КодТелефоннойСтанции = @StationId AND L.КодРасположения = S.КодРасположения
                    AND NOT EXISTS (SELECT 1 FROM ОборудованиеРасположение X WHERE X.КодОборудования = R.КодОборудования AND X.От > R.От)))
   THEN 1 ELSE 0 END -- работающая розетка офиса, свободная либо занятая текущим номером";

    /// <summary>Допустимость розетки на расположениях чернового оборудования. Собственная связь освобождается только от проверки занятости. Параметры: SocketId, PhoneId, LocationIds.</summary>
    public const string SELECT_ТелефонРозеткаДопустимаОборудования = @"
SELECT CASE WHEN EXISTS (
    SELECT 1 FROM vwРозетки S
    WHERE S.КодРозетки = @SocketId
      AND S.Работает = 1
      AND (EXISTS (SELECT 1 FROM vwТелефонныеНомераИзменение P WHERE P.КодТелефонногоНомера = @PhoneId AND P.КодРозетки = @SocketId)
           OR (NOT EXISTS (SELECT 1 FROM vwТелефонныеНомераИзменение P WHERE P.КодРозетки = S.КодРозетки)
               AND NOT EXISTS (SELECT 1 FROM vwЛокальнаяСеть N WHERE N.КодРозетки = S.КодРозетки)))
      AND S.КодРасположения IN (@LocationIds))
   THEN 1 ELSE 0 END -- работающая розетка оборудования, свободная либо занятая текущим номером";

    /// <summary>Синхронизация порта Meridian.</summary>
    public const string SP_ТелефонСинхронизацияMeridian = "dbo.sp_Meridian_PortSync";

    /// <summary>Пункты меню Inventory типов 1–3 в порядке legacy КодТипаЗапроса, КодЗапроса. Параметров нет.</summary>
    public const string SELECT_ЗапросыДляМенюИнвентаризации = @"
SELECT КодЗапроса,       -- стабильный идентификатор запроса
       Запрос,           -- отображаемое название
       ТипЗапроса,       -- 1: инвентаризация; 2: несоответствия; 3: отчёты
       ФормаСписка,      -- внешняя форма либо @ключ конфигурации
       Пиктограмма,      -- изображение пункта меню
       ПунктМенюОтчета,  -- название контекстного отчёта
       ФормаОтчета       -- @ключ формы контекстного отчёта
FROM Запросы
WHERE ТипЗапроса IN (1, 2, 3)
ORDER BY ТипЗапроса, КодЗапроса";

    /// <summary>Строка меню Inventory по идентификатору запроса. Параметр: Id.</summary>
    public const string SELECT_ЗапросДляМенюИнвентаризации = @"
SELECT КодЗапроса,       -- стабильный идентификатор запроса
       Запрос,           -- отображаемое название
       ТипЗапроса,       -- тип запроса
       ФормаСписка,      -- внешняя форма либо @ключ конфигурации
       Пиктограмма,      -- изображение пункта меню
       ПунктМенюОтчета,  -- название контекстного отчёта
       ФормаОтчета       -- @ключ формы контекстного отчёта
FROM Запросы
WHERE КодЗапроса = @Id";

    /// <summary>Пакетный resolver токенов порта. {0} — параметризованные SELECT Token через UNION ALL; TOP 1 без ORDER BY сохраняет legacy.</summary>
    public const string SELECT_Оборудование_СсылкиПоТокенам = @"
SELECT T.Token, R.КодОборудования
FROM ({0}) T
CROSS APPLY (
    SELECT TOP 1 КодОборудования -- идентификатор оборудования
    FROM vwОборудование
    WHERE СетевоеИмя = T.Token -- точное сетевое имя
       OR (CHARINDEX('\', СетевоеИмя) > 0 AND СетевоеИмя LIKE '%\' + T.Token) -- доменный суффикс
       OR MACадрес = T.Token -- основной MAC
       OR MACадрес2 = T.Token -- второй MAC
       OR MACадресILO = T.Token -- MAC ILO
) R";

    /// <summary>Существующий порт локальной сети. Параметр: Id.</summary>
    public const string SELECT_ID_ЛокальнаяСеть = @"
SELECT N.КодЛокальнойСети, -- идентификатор порта
       N.КодОборудования, -- оборудование
       N.Порт, -- номер порта
       N.PoE, -- поддержка PoE
       N.КодРозетки, -- розетка
       N.КодЛицаЗаказчика, -- заказчик
       N.КодСотрудника, -- сотрудник
       N.Подключено, -- исходный текст подключения
       N.Примечания, -- исходное примечание
       N.СрокВозврата, -- календарный срок возврата
       N.Изменил, -- сотрудник изменения
       ISNULL(CH.Сотрудник, '') AS Сотрудник, -- имя изменившего
       N.Изменено -- время изменения UTC
FROM vwЛокальнаяСеть N
LEFT JOIN Сотрудники CH ON N.Изменил = CH.КодСотрудника
WHERE N.КодЛокальнойСети = @Id";

    /// <summary>Сетевое имя оборудования. Параметр: EquipmentId.</summary>
    public const string SELECT_СетевоеИмяОборудованияПоИдентификатору = @"
SELECT СетевоеИмя -- сетевое имя
FROM vwОборудование
WHERE КодОборудования = @EquipmentId";

    /// <summary>Свободные соседние порты. Параметр: КодЛокальнойСети.</summary>
    public const string SELECT_СоседниеПортыНеЗанятые = @"
SELECT КодЛокальнойСети, -- идентификатор порта
       СетевоеИмя + ', порт:' + CONVERT(varchar, Порт) AS Строка -- legacy-подпись
FROM dbo.fn_ЛокальнаяСеть_СоседниеПорты(@КодЛокальнойСети) X
WHERE Занят = 0
ORDER BY СетевоеИмя, Порт";

    /// <summary>Все соседние порты. Параметр: КодЛокальнойСети.</summary>
    public const string SELECT_СоседниеПортыВсе = @"
SELECT КодЛокальнойСети, -- идентификатор порта
       СетевоеИмя + ', порт:' + CONVERT(varchar, Порт) AS Строка -- legacy-подпись
FROM dbo.fn_ЛокальнаяСеть_СоседниеПорты(@КодЛокальнойСети) X
ORDER BY СетевоеИмя, Порт";

    /// <summary>Ближайший офис последней записи расположения оборудования. Параметр: КодОборудования.</summary>
    public const string SELECT_ОфисПоКодуОборудования = @"
DECLARE @LatestLocationId int;
SELECT TOP 1 @LatestLocationId = КодРасположения -- последнее расположение без предположения об офисе
FROM ОборудованиеРасположение
WHERE КодОборудования = @КодОборудования
ORDER BY От DESC;

SELECT TOP 1 O.КодРасположения -- ближайший офисный предок только последнего расположения
FROM vwРасположения L
INNER JOIN vwРасположения O ON O.Офис <> 0 AND O.L <= L.L AND O.R >= L.R
WHERE L.КодРасположения = @LatestLocationId
ORDER BY O.L DESC";

    /// <summary>Работает и свободна либо является текущей розеткой порта. Параметры: CurrentSocketId, OfficeLocationId, Search, LimitPlusOne.</summary>
    public const string SELECT_РозеткиДляСети = @"
SELECT TOP (@LimitPlusOne)
       S.КодРозетки, -- идентификатор
       S.Розетка, -- название
       S.Примечание, -- примечание
       S.КодРасположения, -- расположение
       S.Работает -- работает
FROM vwРозетки S
WHERE S.Работает = 1
  AND (S.КодРозетки = @CurrentSocketId
       OR (NOT EXISTS (SELECT 1 FROM vwТелефонныеНомераИзменение P WHERE P.КодРозетки = S.КодРозетки)
           AND NOT EXISTS (SELECT 1 FROM vwЛокальнаяСеть N WHERE N.КодРозетки = S.КодРозетки)))
  AND (@OfficeLocationId IS NULL OR EXISTS (
       SELECT 1 FROM vwРасположения Parent
       INNER JOIN vwРасположения Child ON Parent.L <= Child.L AND Parent.R >= Child.R
       WHERE Parent.КодРасположения = @OfficeLocationId AND Child.КодРасположения = S.КодРасположения))
  AND (@Search = '' OR S.Розетка LIKE '%' + @Search + '%')
ORDER BY S.Розетка";

    /// <summary>Розетка по ID без ограничения занятостью для восстановления текущего значения. Параметр: Id.</summary>
    public const string SELECT_РозеткаДляСетиПоИдентификатору = @"
SELECT КодРозетки, -- идентификатор
       Розетка, -- название
       Примечание, -- примечание
       КодРасположения, -- расположение
       Работает -- работает
FROM vwРозетки
WHERE КодРозетки = @Id";

    /// <summary>Обычное атомарное обновление порта с защитой от устаревшей записи.</summary>
    public const string UPDATE_ЛокальнаяСеть = @"
    DECLARE @SourceChanged datetime;
    SELECT @SourceChanged = Изменено
    FROM vwЛокальнаяСеть WITH (UPDLOCK, HOLDLOCK)
    WHERE КодЛокальнойСети = @Id;
    IF @SourceChanged IS NULL OR @ExpectedChangedAt IS NULL OR @SourceChanged <> @ExpectedChangedAt
    BEGIN SELECT 1; RETURN; END; -- запись недоступна или устарела
    IF NOT EXISTS (SELECT 1 FROM ЛицаЗаказчики WHERE КодЛица = @PersonCustomerId)
    BEGIN SELECT 2; RETURN; END; -- заказчик не существует
    UPDATE vwЛокальнаяСеть
    SET КодРозетки = @SocketId,
        КодЛицаЗаказчика = @PersonCustomerId,
        КодСотрудника = @EmployeeId,
        Подключено = @Connected,
        Примечания = @Description,
        СрокВозврата = @ReturnDate
    WHERE КодЛокальнойСети = @Id;
    SELECT 0; -- успех";

    /// <summary>Атомарное переключение на свободный соседний порт; сроки возврата обеих записей не меняются.</summary>
    public const string SWITCH_ЛокальнаяСеть = @"
    DECLARE @SourceChanged datetime;
    DECLARE @TargetFree bit;
    DECLARE @TargetChanged datetime;
    SELECT @SourceChanged = Изменено
    FROM vwЛокальнаяСеть WITH (UPDLOCK, HOLDLOCK)
    WHERE КодЛокальнойСети = @Id;
    SELECT @TargetFree = CASE WHEN КодРозетки IS NULL AND КодСотрудника IS NULL AND Подключено = '' THEN 1 ELSE 0 END,
           @TargetChanged = Изменено
    FROM vwЛокальнаяСеть WITH (UPDLOCK, HOLDLOCK)
    WHERE КодЛокальнойСети = @TargetId;
    IF @SourceChanged IS NULL OR @ExpectedChangedAt IS NULL OR @SourceChanged <> @ExpectedChangedAt
    BEGIN SELECT 1; RETURN; END; -- источник недоступен или устарел
    IF NOT EXISTS (SELECT 1 FROM ЛицаЗаказчики WHERE КодЛица = @PersonCustomerId)
    BEGIN SELECT 2; RETURN; END; -- заказчик не существует
    IF @TargetFree IS NULL OR @TargetFree <> 1 OR @TargetChanged IS NULL OR
        @ExpectedTargetChangedAt IS NULL OR @TargetChanged <> @ExpectedTargetChangedAt OR @TargetId = @Id OR NOT EXISTS (
        SELECT 1 FROM dbo.fn_ЛокальнаяСеть_СоседниеПорты(@Id) WHERE КодЛокальнойСети = @TargetId)
    BEGIN SELECT 3; RETURN; END; -- цель не является свободным соседним портом
    UPDATE vwЛокальнаяСеть
    SET КодЛицаЗаказчика = @PersonCustomerId, Примечания = '', Подключено = '', КодСотрудника = NULL, КодРозетки = NULL
    WHERE КодЛокальнойСети = @Id;
    UPDATE vwЛокальнаяСеть
    SET КодЛицаЗаказчика = @PersonCustomerId, Примечания = @Description, Подключено = @Connected,
        КодСотрудника = @EmployeeId, КодРозетки = @SocketId
    WHERE КодЛокальнойСети = @TargetId;
    SELECT 0; -- успех";

    /// <summary>Атомарный обмен двух соседних портов с временным освобождением розетки источника; сроки возврата не меняются.</summary>
    public const string EXCHANGE_ЛокальнаяСеть = @"
    DECLARE @SourceChanged datetime;
    DECLARE @TargetCustomerId int;
    DECLARE @TargetChanged datetime;
    DECLARE @TargetDescription varchar(max);
    DECLARE @TargetConnected varchar(max);
    DECLARE @TargetEmployeeId int;
    DECLARE @TargetSocketId int;
    SELECT @SourceChanged = Изменено
    FROM vwЛокальнаяСеть WITH (UPDLOCK, HOLDLOCK)
    WHERE КодЛокальнойСети = @Id;
    SELECT @TargetCustomerId = КодЛицаЗаказчика,
           @TargetDescription = Примечания,
           @TargetConnected = Подключено,
           @TargetEmployeeId = КодСотрудника,
           @TargetSocketId = КодРозетки,
           @TargetChanged = Изменено
    FROM vwЛокальнаяСеть WITH (UPDLOCK, HOLDLOCK)
    WHERE КодЛокальнойСети = @TargetId;
    IF @SourceChanged IS NULL OR @ExpectedChangedAt IS NULL OR @SourceChanged <> @ExpectedChangedAt
    BEGIN SELECT 1; RETURN; END; -- источник недоступен или устарел
    IF NOT EXISTS (SELECT 1 FROM ЛицаЗаказчики WHERE КодЛица = @PersonCustomerId)
    BEGIN SELECT 2; RETURN; END; -- заказчик не существует
    IF @TargetCustomerId IS NULL OR @TargetChanged IS NULL OR @ExpectedTargetChangedAt IS NULL OR
        @TargetChanged <> @ExpectedTargetChangedAt OR @TargetId = @Id OR NOT EXISTS (
        SELECT 1 FROM dbo.fn_ЛокальнаяСеть_СоседниеПорты(@Id) WHERE КодЛокальнойСети = @TargetId)
    BEGIN SELECT 3; RETURN; END; -- цель не является соседним портом
    UPDATE vwЛокальнаяСеть
    SET КодЛицаЗаказчика = @TargetCustomerId, Примечания = @TargetDescription, Подключено = @TargetConnected,
        КодСотрудника = @TargetEmployeeId, КодРозетки = NULL
    WHERE КодЛокальнойСети = @Id;
    UPDATE vwЛокальнаяСеть
    SET КодЛицаЗаказчика = @PersonCustomerId, Примечания = @Description, Подключено = @Connected,
        КодСотрудника = @EmployeeId, КодРозетки = @SocketId
    WHERE КодЛокальнойСети = @TargetId;
    UPDATE vwЛокальнаяСеть
    SET КодРозетки = @TargetSocketId
    WHERE КодЛокальнойСети = @Id;
    SELECT 0; -- успех";

    /// <summary>Проверка актуального PoE-порта и вызов legacy-процедуры. Параметр: КодЛокальнойСети; timeout 120 секунд.</summary>
    public const string EXEC_ResetPoEport = @"
IF NOT EXISTS (SELECT 1 FROM vwЛокальнаяСеть WHERE КодЛокальнойСети = @КодЛокальнойСети AND PoE = 1)
    RAISERROR('Операция PoE недоступна для этой записи.', 16, 1);
ELSE
    EXEC dbo.sp_ResetPoEport @КодЛокальнойСети = @КодЛокальнойСети;";

    /// <summary>Права на регистрацию выполнения регламентных работ в текущем SQL-контексте.</summary>
    internal const string SELECT_РегламентныеРаботыРазрешение =
        "SELECT CONVERT(bit, ISNULL(HAS_PERMS_BY_NAME(N'dbo.РегламентныеРаботыВыполнение', 'OBJECT', 'INSERT'), 0));";

    /// <summary>Время UTC БД и регламентные работы с фильтром и сортировкой.</summary>
    internal const string SELECT_РегламентныеРаботы = """
        SELECT GETUTCDATE(); -- текущее время UTC SQL Server
        SELECT КодРегламентныхРабот AS Id, -- ключ работы
               ВыполнитьДо AS Deadline, -- локальный срок в часовом поясе источника
               РегламентнаяРабота AS Name, -- название
               Ответственный AS Responsible, -- назначенный ответственный
               Ссылка AS Instruction, -- инструкция
               ПоследнееВыполнение AS LastCompleted, -- локальное время выполнения из GETDATE() триггера
               Сотрудник AS EmployeeName, -- ФИО исполнителя
               КодСотрудника AS EmployeeId -- ключ исполнителя для перехода
        FROM dbo.vwРегламентныеРаботы
        WHERE {0}
        ORDER BY {1};
        """;

    /// <summary>Возвращает ограниченный набор различных значений колонки фильтра.</summary>
    internal const string SELECT_РегламентныеРаботыЗначенияФильтра = """
        SELECT DISTINCT TOP (@sampleLimit) {0} AS Value -- значение утверждённой колонки
        FROM dbo.vwРегламентныеРаботы
        ORDER BY Value;
        """;

    /// <summary>Проверяет существование и утверждение работы перед записью.</summary>
    internal const string SELECT_РегламентнаяРаботаДоступна = """
        SELECT CONVERT(bit, CASE WHEN EXISTS (
            SELECT 1 FROM dbo.vwРегламентныеРаботы
            WHERE КодРегламентныхРабот = @id AND РегламентнаяРабота NOT LIKE '*%'
        ) THEN 1 ELSE 0 END); -- утверждённая работа доступна в представлении
        """;

    /// <summary>Регистрирует выполнение. Исполнителя и время устанавливает БД.</summary>
    internal const string INSERT_РегламентныеРаботыВыполнение =
        "INSERT INTO dbo.РегламентныеРаботыВыполнение (КодРегламентныхРабот) VALUES (@id);";


    /// <summary>Серверная дата и разрешения действующего контрактa расписания.</summary>
    internal const string SELECT_ДежурствоКонтекст = """
        SELECT CONVERT(date, GETDATE()) AS Today,
               CONVERT(bit, CASE WHEN (SYSTEM_USER LIKE N'%\Vladimir' OR SYSTEM_USER LIKE N'%\Administrator' OR SYSTEM_USER LIKE N'%\Anatoly')
                   AND HAS_DBACCESS(N'ЗаявкиIT') = 1
                   AND OBJECT_ID(N'ЗаявкиIT.dbo.sp_ПересчитатьПланРабот', 'P') IS NOT NULL
                   AND HAS_PERMS_BY_NAME(N'dbo.ДежурныеИнженерыРасписание', 'OBJECT', 'INSERT') = 1
                   THEN 1 ELSE 0 END) AS CanInsert,
               CONVERT(bit, CASE WHEN (SYSTEM_USER LIKE N'%\Vladimir' OR SYSTEM_USER LIKE N'%\Administrator' OR SYSTEM_USER LIKE N'%\Anatoly')
                   AND HAS_DBACCESS(N'ЗаявкиIT') = 1
                   AND OBJECT_ID(N'ЗаявкиIT.dbo.sp_ПересчитатьПланРабот', 'P') IS NOT NULL
                   AND HAS_PERMS_BY_NAME(N'dbo.ДежурныеИнженерыРасписание', 'OBJECT', 'UPDATE') = 1
                   THEN 1 ELSE 0 END) AS CanUpdate,
               CONVERT(bit, CASE WHEN OBJECT_ID(N'ЗаявкиIT.dbo.НерабочиеДни', 'U') IS NOT NULL
                   AND OBJECT_ID(N'ЗаявкиIT.dbo.sp_НерабочиеДниIns', 'P') IS NOT NULL
                   AND OBJECT_ID(N'ЗаявкиIT.dbo.sp_НерабочиеДниDel', 'P') IS NOT NULL
                   THEN 1 ELSE 0 END) AS CanChangeTimeOff;
        """;

    /// <summary>Первый свободный день от известной серверной даты.</summary>
    internal const string SELECT_ДежурствоСвободныйДень = """
        WITH Schedule AS (
            SELECT Дата FROM dbo.ДежурныеИнженерыРасписание WHERE Дата >= @today
            UNION ALL SELECT DATEADD(day, -1, @today)
        )
        SELECT DATEADD(day, 1, MIN(s.Дата))
        FROM Schedule s
        WHERE NOT EXISTS (SELECT 1 FROM Schedule nextDay WHERE nextDay.Дата = DATEADD(day, 1, s.Дата));
        """;

    /// <summary>Снимок карточки и рассчитанные БД поля закрытия. Подстановка 0 — фиксированный режим блокировки.</summary>
    internal const string SELECT_ДежурствоКарточка = """
        SELECT d.Дата AS DutyDate, d.КодСотрудника AS PlannedId, d.КодСотрудникаФакт AS ActualId,
               d.КодЛицаРаботодателяФакт AS EmployerId, d.РабочийДень AS WorkDay, d.Оплата AS Payment,
               d.ДатаОтгула AS TimeOff, d.Закрыто AS Closed, d.Изменил AS ChangedById, d.Изменено AS ChangedAt,
               p.Сотрудник AS PlannedName, f.Сотрудник AS ActualName, e.Сотрудник AS ChangedByName
        FROM dbo.ДежурныеИнженерыРасписание d {0}
        LEFT JOIN dbo.Сотрудники p ON p.КодСотрудника = d.КодСотрудника
        LEFT JOIN dbo.Сотрудники f ON f.КодСотрудника = d.КодСотрудникаФакт
        LEFT JOIN dbo.Сотрудники e ON e.КодСотрудника = d.Изменил
        WHERE d.Дата = @date;
        """;

    /// <summary>Кандидаты на дежурство со статистикой по эффективному инженеру за месяц.</summary>
    internal const string SELECT_ДежурствоИнженеры = """
        SELECT TOP (@limit) e.КодСотрудника AS Id, e.Сотрудник AS Name,
               tally.Total, tally.Weekends
        FROM dbo.Сотрудники e
        LEFT JOIN (
            SELECT ISNULL(КодСотрудникаФакт, КодСотрудника) AS EngineerId, COUNT(*) AS Total,
                   SUM(CASE WHEN РабочийДень = 0 THEN 1 ELSE 0 END) AS Weekends
            FROM dbo.ДежурныеИнженерыРасписание
            WHERE Дата >= @month AND Дата < DATEADD(month, 1, @month) AND РабочийДень IS NOT NULL
            GROUP BY ISNULL(КодСотрудникаФакт, КодСотрудника)
        ) tally ON tally.EngineerId = e.КодСотрудника
        WHERE e.Состояние = 0 AND (@id IS NULL OR e.КодСотрудника = @id)
          AND (@search IS NULL OR e.Сотрудник LIKE @search ESCAPE '~' OR e.КодСотрудника = @code)
          AND EXISTS (SELECT 1 FROM dbo.РолиСотрудников r WHERE r.КодСотрудника = e.КодСотрудника AND r.КодРоли = @engineerRole)
        ORDER BY e.Сотрудник, e.КодСотрудника;
        """;

    /// <summary>Календарь сотрудника по территории рабочего места и календарю праздников.</summary>
    internal const string SELECT_ДежурствоРабочийДень = """
        SELECT CONVERT(bit, CASE WHEN ISNULL((
            SELECT h.РабочийВыходной
            FROM dbo.Праздники h
            JOIN dbo.Территории parent ON parent.КодТерритории = h.КодТерритории
            JOIN dbo.Территории office ON parent.L <= office.L AND parent.R >= office.R
            WHERE h.Дата = @date AND office.КодТерритории = ISNULL((
                SELECT TOP (1) parentLocation.КодТерритории
                FROM dbo.РабочиеМеста seat
                JOIN dbo.Расположения location ON location.КодРасположения = seat.КодРасположения
                JOIN dbo.Расположения parentLocation ON location.L >= parentLocation.L AND location.R <= parentLocation.R
                WHERE seat.КодСотрудника = @employeeId AND parentLocation.КодТерритории IS NOT NULL
                ORDER BY parentLocation.L DESC
            ), @fallbackTerritory)
        ), CASE WHEN (DATEDIFF(day, '19000101', @date) % 7 + 7) % 7 < 5 THEN 1 ELSE 0 END) = 1 THEN 1 ELSE 0 END);
        """;

    /// <summary>Добавляет плановую запись.</summary>
    internal const string INSERT_Дежурство = "INSERT dbo.ДежурныеИнженерыРасписание (Дата, КодСотрудника) VALUES (@date, @engineerId);";
    /// <summary>Меняет планового инженера.</summary>
    internal const string UPDATE_ДежурствоПлан = "UPDATE dbo.ДежурныеИнженерыРасписание SET КодСотрудника = @engineerId WHERE Дата = @date;";
    /// <summary>Пишет факт. Расчёт оплаты, аудит и календарь выполняет триггер.</summary>
    internal const string UPDATE_ДежурствоФакт = """
        UPDATE dbo.ДежурныеИнженерыРасписание
        SET КодСотрудникаФакт = @actualId, ДатаОтгула = @timeOff, Закрыто = @close WHERE Дата = @date;
        """;

    /// <summary>Ищет интервалы отгула, связанные со старым сотрудником и прежней датой.</summary>
    internal const string SELECT_ДежурствоИнтервалыОтгула = """
        SELECT TOP (2) КодНерабочихДней -- идентификатор для штатной процедуры
        FROM ЗаявкиIT.dbo.НерабочиеДни WITH (UPDLOCK, HOLDLOCK)
        WHERE КодСотрудника = @employeeId AND От = @timeOff AND До = DATEADD(day, 1, @timeOff)
          AND Описание = N'Отгул за дежурство';
        """;

    /// <summary>Проверяет ссылки других закрытых дежурств на тот же отгул.</summary>
    internal const string SELECT_ДежурствоДругойВладелецОтгула = """
        SELECT CONVERT(bit, CASE WHEN EXISTS (SELECT 1 FROM dbo.ДежурныеИнженерыРасписание WITH (UPDLOCK, HOLDLOCK)
            WHERE Дата <> @date AND Закрыто = 1 AND ДатаОтгула = @timeOff AND ISNULL(КодСотрудникаФакт, КодСотрудника) = @employeeId)
            THEN 1 ELSE 0 END);
        """;

    /// <summary>Штатное удаление интервала отгула.</summary>
    internal const string DELETE_ДежурствоОтгул = "EXEC ЗаявкиIT.dbo.sp_НерабочиеДниDel @КодНерабочихДней = @intervalId;";
    /// <summary>Штатная регистрация интервала [дата отгула, следующий день).</summary>
    internal const string INSERT_ДежурствоОтгул = """
        DECLARE @next date = DATEADD(day, 1, @timeOff);
        EXEC ЗаявкиIT.dbo.sp_НерабочиеДниIns @КодСотрудника = @employeeId,
            @От = @timeOff, @До = @next, @Описание = N'Отгул за дежурство';
        """;

    /// <summary>Разрешения на операции с представлением значений атрибутов пула.</summary>
    internal const string SELECT_АтрибутПулаПрава = """
        SELECT CONVERT(bit, ISNULL(HAS_PERMS_BY_NAME(N'dbo.vwАтрибутыТелефоновПула','OBJECT','SELECT'),0)) AS CanRead,
               CONVERT(bit, ISNULL(HAS_PERMS_BY_NAME(N'dbo.vwАтрибутыТелефоновПула','OBJECT','INSERT'),0)) AS CanInsert,
               CONVERT(bit, ISNULL(HAS_PERMS_BY_NAME(N'dbo.vwАтрибутыТелефоновПула','OBJECT','UPDATE'),0)) AS CanUpdate,
               CONVERT(bit, ISNULL(HAS_PERMS_BY_NAME(N'dbo.vwАтрибутыТелефоновПула','OBJECT','DELETE'),0)) AS CanDelete;
        """;

    /// <summary>Уникальные типы для подстановок по правилам редактора телефонных шаблонов.</summary>
    internal const string SELECT_ТипыАтрибутовДляШаблона = """
        --уникальный список аттрибутов
        SET NOCOUNT ON
        DECLARE @ТипыАтрибутовТелефонов TABLE (ТипАтрибутаТелефона varchar(50) PRIMARY KEY, Описание varchar(1000))
        DECLARE @Разобрать TABLE (Код int IDENTITY(1,1) ,ТипАтрибутаТелефона varchar(50), Описание varchar(1000))

        INSERT @ТипыАтрибутовТелефонов SELECT ТипАтрибутаТелефона, Описание FROM dbo.ТипыАтрибутовТелефонов WHERE ТипАтрибутаТелефона NOT LIKE '%[0-9]'
        INSERT @Разобрать SELECT ТипАтрибутаТелефона, Описание FROM dbo.ТипыАтрибутовТелефонов WHERE ТипАтрибутаТелефона LIKE '%[0-9]'

        DECLARE @Код int = 0, @ТипАтрибутаТелефона varchar(50), @Описание varchar(1000)

        WHILE EXISTS(SELECT * FROM @Разобрать WHERE Код > @Код)
        BEGIN
            SELECT TOP 1 @Код = Код, @ТипАтрибутаТелефона = ТипАтрибутаТелефона, @Описание = Описание FROM @Разобрать WHERE Код > @Код ORDER BY Код

            WHILE LEN(@ТипАтрибутаТелефона) > 0
            BEGIN
                IF RIGHT(@ТипАтрибутаТелефона, 1) LIKE '[0-9]'
                    SET @ТипАтрибутаТелефона = LEFT(@ТипАтрибутаТелефона, LEN(@ТипАтрибутаТелефона)-1)
                ELSE
                    BREAK
            END

            WHILE LEN(@Описание) > 0
            BEGIN
                IF RIGHT(@Описание, 1) LIKE '[0-9]'
                    SET @Описание = LEFT(@Описание, LEN(@Описание)-1)
                ELSE
                    BREAK
            END

            IF LEN(@ТипАтрибутаТелефона)=0
                SELECT TOP 1 @ТипАтрибутаТелефона = ТипАтрибутаТелефона FROM @Разобрать WHERE Код = @Код

            IF LEN(@Описание)=0
                SELECT TOP 1 @Описание = Описание FROM @Разобрать WHERE Код = @Код

            IF NOT EXISTS(SELECT * FROM @ТипыАтрибутовТелефонов  WHERE ТипАтрибутаТелефона = @ТипАтрибутаТелефона)
                INSERT @ТипыАтрибутовТелефонов VALUES(@ТипАтрибутаТелефона, @Описание)
        END

        SELECT ТипАтрибутаТелефона AS [Type], Описание AS [Description] FROM @ТипыАтрибутовТелефонов ORDER BY ТипАтрибутаТелефона
        """;

    /// <summary>Три набора данных — пул, тип, строка значения с аудитом. Режим блокировки задаёт код Entities.</summary>
    internal const string SELECT_АтрибутПулаКарточка = """
        SELECT ПулТелефона FROM dbo.vwПулыТелефонов WHERE КодПулаТелефонов = @poolId;
        SELECT ТипАтрибутаТелефона AS [Type], Описание AS [Description]
        FROM dbo.ТипыАтрибутовТелефонов
        WHERE ТипАтрибутаТелефона = CONVERT(varchar(50), @type COLLATE Cyrillic_General_CI_AS);
        SELECT a.Значение AS [Value], a.Изменил AS ChangedBy, a.Изменено AS ChangedAt, e.Сотрудник AS ChangedByName
        FROM dbo.vwАтрибутыТелефоновПула a {0}
        LEFT JOIN dbo.Сотрудники e ON e.КодСотрудника = a.Изменил
        WHERE a.КодПулаТелефонов = @poolId AND a.ТипАтрибутаТелефона = CONVERT(varchar(50), @type COLLATE Cyrillic_General_CI_AS);
        """;

    /// <summary>Вставляет значение для пары и возвращает число изменённых строк.</summary>
    internal const string INSERT_АтрибутПула = """
        INSERT dbo.vwАтрибутыТелефоновПула (КодПулаТелефонов, ТипАтрибутаТелефона, Значение)
        VALUES (@poolId, CONVERT(varchar(50), @type COLLATE Cyrillic_General_CI_AS),
                        CONVERT(varchar(150), @value COLLATE Cyrillic_General_CI_AS));
        SELECT @@ROWCOUNT;
        """;

    /// <summary>Меняет только значение одной пары и возвращает число изменённых строк.</summary>
    internal const string UPDATE_АтрибутПула = """
        UPDATE dbo.vwАтрибутыТелефоновПула
        SET Значение = CONVERT(varchar(150), @value COLLATE Cyrillic_General_CI_AS)
        WHERE КодПулаТелефонов = @poolId AND ТипАтрибутаТелефона = CONVERT(varchar(50), @type COLLATE Cyrillic_General_CI_AS);
        SELECT @@ROWCOUNT;
        """;

    /// <summary>Удаляет одну пару и возвращает число затронутых строк.</summary>
    internal const string DELETE_АтрибутПула = """
        DELETE dbo.vwАтрибутыТелефоновПула
        WHERE КодПулаТелефонов = @poolId AND ТипАтрибутаТелефона = CONVERT(varchar(50), @type COLLATE Cyrillic_General_CI_AS);
        SELECT @@ROWCOUNT;
        """;

    /// <summary>SQL-разрешения представления параметров Билайн и исключения действующего триггера.</summary>
    internal const string SELECT_БилайнПрава = """
        SELECT CONVERT(bit, ISNULL(HAS_PERMS_BY_NAME(N'dbo.vwПараметрыДоговоровСвязиБилайн','OBJECT','SELECT'),0)) AS CanRead,
               CONVERT(bit, ISNULL(HAS_PERMS_BY_NAME(N'dbo.vwПараметрыДоговоровСвязиБилайн','OBJECT','UPDATE'),0)) AS CanUpdate,
               CONVERT(bit, CASE WHEN SYSTEM_USER LIKE N'%\ITManagerAssistant' OR SYSTEM_USER LIKE N'%\Vladimir'
                    THEN 1 ELSE 0 END) AS NamedWriter;
        """;

    /// <summary>Параметры одной записи, сведения договора и активной SIM. Блокировка выбирается только кодом Entities.</summary>
    internal const string SELECT_БилайнКарточка = """
        SELECT p.НомерДоговора AS Number,
               ISNULL(main.НомерДокумента, p.НомерДоговора) AS BaseNumber,
               CASE WHEN p.НомерТелефонаМобильногоБюджета = '' THEN '' ELSE p.НомерДоговора END AS BudgetNumber,
               p.НомерТелефонаМобильногоБюджета AS BudgetPhone, sim.КодОборудования AS EquipmentId,
               ISNULL(contract.Заказчик, main.Заказчик) AS Customer,
               CASE WHEN p.НомерТелефонаМобильногоБюджета = '' THEN '' ELSE p.ИмяПользователяВБилайн END AS UserName,
               p.Актуальность AS Actual, p.TimeZone, p.EmailМенеджера AS EmailManager,
               CONVERT(bit, CASE WHEN p.КодЛичногоКабинетаПользователя IS NULL THEN 0 ELSE 1 END) AS HasAccount,
               p.Изменил AS ChangedBy, p.Изменено AS ChangedAt, employee.Сотрудник AS ChangedByName
        FROM dbo.vwПараметрыДоговоровСвязиБилайн p {0}
        LEFT JOIN (
            SELECT s.НомерТелефона,s.КодОборудования,s.КодДоговора
            FROM dbo.vwSIMКарты s JOIN dbo.vwОборудование e ON e.КодОборудования = s.КодОборудования
            WHERE e.Списано IS NULL
        ) sim ON p.НомерТелефонаМобильногоБюджета <> '' AND p.НомерТелефонаМобильногоБюджета = sim.НомерТелефона
        LEFT JOIN dbo.ДоговорыСвязи main ON main.КодДокумента = sim.КодДоговора
        LEFT JOIN dbo.ДоговорыСвязи contract ON contract.НомерДокумента = p.НомерДоговора AND contract.КодЛицаИсполнителя = @beeline
        LEFT JOIN dbo.Сотрудники employee ON employee.КодСотрудника = p.Изменил
        WHERE p.НомерДоговора = @id;
        """;

    /// <summary>Изменяет только два поля и возвращает число затронутых договоров.</summary>
    internal const string UPDATE_БилайнПараметры = """
        UPDATE dbo.vwПараметрыДоговоровСвязиБилайн
        SET TimeZone = CONVERT(varchar(32), @timeZone COLLATE Cyrillic_General_CI_AS),
            EmailМенеджера = CONVERT(varchar(50), @email COLLATE Cyrillic_General_CI_AS)
        WHERE НомерДоговора = @id;
        SELECT @@ROWCOUNT;
        """;

    #region Locations Search

    /// <summary>Общая проекция дерева расположений.</summary>
    private const string LocationsTreeScope = """
        WITH ScopeRows AS (
            SELECT t.КодРасположения AS Id,                 -- код расположения
                   t.Расположение AS Text,                 -- краткое наименование
                   t.Parent AS ParentId,                   -- родительский код
                   t.L AS [Left], t.R AS [Right],          -- границы nested set
                   ISNULL(t.РасположениеPath1,'') AS LocationPath, -- полный путь
                   CONVERT(int,t.РабочееМесто) AS WorkPlace, -- тип рабочего места
                   CONVERT(int,t.Офис) AS Office,           -- признак офиса/серверной
                   CONVERT(bit,t.Закрыто) AS Closed,        -- закрытое расположение
                   ISNULL(workers.EmployeeCount,0) AS EmployeeCount, -- работающие сотрудники
                   CONVERT(bit,CASE WHEN organized.КодРасположения IS NULL THEN 0 ELSE 1 END) AS OrganizedWorkplace,
                   t.Изменил AS ChangedBy,                  -- код изменившего
                   employee.Сотрудник AS ChangedByName,      -- имя изменившего
                   t.Изменено AS ChangedAt                  -- UTC дата изменения
            FROM dbo.vwРасположения t
            LEFT JOIN dbo.vwРасположенияОрганизованыРабочиеМеста organized
              ON organized.КодРасположения=t.КодРасположения
            LEFT JOIN dbo.Сотрудники employee ON employee.КодСотрудника=t.Изменил
            LEFT JOIN (
                SELECT workplace.КодРасположения, COUNT(*) AS EmployeeCount
                FROM dbo.РабочиеМеста workplace
                JOIN dbo.Сотрудники employee ON employee.КодСотрудника=workplace.КодСотрудника
                WHERE employee.Состояние=0
                GROUP BY workplace.КодРасположения
            ) workers ON workers.КодРасположения=t.КодРасположения
        )
        """;

    /// <summary>Пакетная проверка расположений вне временной выдачи.</summary>
    internal static string LocationChoices => LocationsTreeScope +
        " SELECT * FROM ScopeRows WHERE Id IN @Ids ORDER BY Id";

    private const string LocationsTreeChildren = """
        CONVERT(bit,CASE WHEN EXISTS (SELECT 1 FROM ScopeRows child WHERE child.ParentId=n.Id) THEN 1 ELSE 0 END) AS HasChildren
        """;

    /// <summary>Один уровень дерева без закрытых узлов.</summary>
    internal static readonly string SELECT_LocationsTreeLevel = $"""
        {LocationsTreeScope}
        SELECT n.*, {LocationsTreeChildren}
        FROM ScopeRows n
        WHERE (n.ParentId=@ParentId OR (@ParentId IS NULL AND n.ParentId IS NULL)) AND n.Closed=0
        ORDER BY n.[Left],n.Id;
        """;

    /// <summary>Путь от корня до выбранного расположения.</summary>
    internal static readonly string SELECT_LocationsTreePath = $"""
        {LocationsTreeScope}
        SELECT ancestor.Id FROM ScopeRows ancestor JOIN ScopeRows target
          ON ancestor.[Left]<=target.[Left] AND target.[Right]<=ancestor.[Right]
        WHERE target.Id=@Id ORDER BY ancestor.[Left];
        """;

    /// <summary>Счётчик совпадений и до 100 совпадений с предками.</summary>
    internal static string SELECT_LocationsTreeFilter(string predicate) => $"""
        {LocationsTreeScope}
        SELECT COUNT(*) FROM ScopeRows WHERE {predicate};
        {LocationsTreeScope}, Matches AS (
            SELECT TOP (@Limit) Id,[Left],[Right] FROM ScopeRows WHERE {predicate} ORDER BY [Left]
        )
        SELECT n.*, {LocationsTreeChildren},
          CONVERT(bit,CASE WHEN EXISTS(SELECT 1 FROM Matches m WHERE m.Id=n.Id) THEN 1 ELSE 0 END) AS IsMatch,
          CONVERT(bit,CASE WHEN EXISTS(SELECT 1 FROM Matches m WHERE n.[Left]<m.[Left] AND m.[Right]<n.[Right]) THEN 1 ELSE 0 END) AS HasMatchChildren
        FROM ScopeRows n
        WHERE EXISTS(SELECT 1 FROM Matches m WHERE n.[Left]<=m.[Left] AND m.[Right]<=n.[Right])
        ORDER BY n.[Left],n.Id;
        """;

    /// <summary>Расположение розетки по её коду.</summary>
    internal const string SELECT_LocationSocketLocation = """
        SELECT TOP (1) КодРасположения AS LocationId -- расположение розетки
        FROM dbo.vwРозетки WHERE КодРозетки=@Id ORDER BY КодРасположения;
        """;

    /// <summary>Карточка расположения и название территории.</summary>
    internal const string SELECT_LocationDetails = """
        SELECT l.КодРасположения AS Id,                 -- код расположения
               l.Расположение AS Name,                  -- краткое наименование
               ISNULL(l.РасположениеPath1,'') AS LocationPath, -- полный путь
               l.Parent AS ParentId, l.L AS [Left], l.R AS [Right], -- иерархия
               CONVERT(int,l.РабочееМесто) AS WorkPlace, -- рабочее место
               CONVERT(int,l.Офис) AS Office,            -- офис/серверная
               CONVERT(bit,l.Закрыто) AS Closed,         -- закрыто
               l.КодТерритории AS TerritoryId,           -- код территории
               territory.Территория AS TerritoryName,    -- наименование территории
               l.Изменил AS ChangedBy, employee.Сотрудник AS ChangedByName, l.Изменено AS ChangedAt -- изменение
        FROM dbo.vwРасположения l
        LEFT JOIN dbo.Территории territory ON territory.КодТерритории=l.КодТерритории
        LEFT JOIN dbo.Сотрудники employee ON employee.КодСотрудника=l.Изменил
        WHERE l.КодРасположения=@Id;
        """;

    /// <summary>Ближайший принтер по nested-set границам.</summary>
    internal const string SELECT_LocationNearestPrinter = """
        DECLARE @NetworkName varchar(50)='', @LocationId int, @LocationPath varchar(500)='';
        SET @NetworkName=dbo.fn_БлижайшийПринтер(@L,@R);
        IF @NetworkName<>''
            SELECT @LocationId=location.КодРасположения,@LocationPath=l.РасположениеPath1
            FROM dbo.vwОборудование equipment
            JOIN dbo.ОборудованиеРасположение location ON location.КодОборудования=equipment.КодОборудования
            LEFT JOIN dbo.vwРасположения l ON l.КодРасположения=location.КодРасположения
            WHERE equipment.СетевоеИмя=@NetworkName
              AND NOT EXISTS(SELECT 1 FROM dbo.ОборудованиеРасположение later
                             WHERE later.КодОборудования=equipment.КодОборудования AND later.От>location.От);
        SELECT @NetworkName AS NetworkName, -- сетевое имя принтера
               @LocationId AS LocationId,   -- расположение принтера
               ISNULL(@LocationPath,'') AS LocationPath; -- путь расположения
        """;

    /// <summary>Работающие сотрудники расположения.</summary>
    internal const string SELECT_LocationWorkingEmployees = """
        SELECT workplace.КодСотрудника AS Id, -- код сотрудника
               employee.Сотрудник AS Name     -- имя сотрудника
        FROM dbo.РабочиеМеста workplace
        JOIN dbo.Сотрудники employee ON employee.КодСотрудника=workplace.КодСотрудника
        WHERE employee.Состояние=0 AND workplace.КодРасположения=@LocationId
        ORDER BY employee.Сотрудник;
        """;

    /// <summary>Личное состояние дерева расположений.</summary>
    internal const string SELECT_LocationViewState = "SELECT Значение FROM dbo.vwНастройки WHERE КодНастройкиКлиента=@Clid AND КодНастройкиОбщей=0 AND Параметр='InvLocTreeState';";

    /// <summary>Сохранение личного состояния дерева расположений.</summary>
    internal const string INSERT_LocationViewState = "INSERT dbo.vwНастройки (КодНастройкиКлиента,КодНастройкиОбщей,Параметр,Значение) VALUES (@Clid,0,'InvLocTreeState',@Value);";

    /// <summary>Розетки расположения с телефонными и сетевыми подключениями.</summary>
    internal const string SELECT_LocationSockets = """
        SELECT socket.КодРозетки AS Id,                 -- код розетки
               socket.Розетка AS SocketName,            -- наименование розетки
               CONVERT(bit,socket.Работает) AS IsActive, -- работает
               ISNULL(socket.Примечание,'') AS Notes,   -- примечание
               phone.КодТелефонногоНомера AS PhoneId,   -- телефонный номер ID
               ISNULL(phone.ПолныйНомер,'') AS PhoneNumber, -- полный номер
               phoneEmployee.КодСотрудника AS PhoneEmployeeId, -- сотрудник телефона ID
               ISNULL(phoneEmployee.Сотрудник,'') AS PhoneEmployee, -- сотрудник телефона
               ISNULL(phone.Подключено,'') AS PhoneConnected, -- подключение телефона
               network.КодЛокальнойСети AS NetworkId,   -- локальная сеть ID
               ISNULL(equipment.СетевоеИмя+'_'+CONVERT(varchar,network.Порт),'') AS NetworkNamePort, -- сеть и порт
               networkEmployee.КодСотрудника AS NetworkEmployeeId, -- сотрудник сети ID
               ISNULL(networkEmployee.Сотрудник,'') AS NetworkEmployee, -- сотрудник сети
               ISNULL(network.Подключено,'') AS NetworkConnected, -- подключённое оборудование
               socket.Изменил AS ChangedBy,             -- изменил ID
               ISNULL(changed.Сотрудник,'') AS ChangedByName, -- изменил ФИО
               socket.Изменено AS ChangedAt             -- изменено UTC
        FROM dbo.vwРозетки socket
        LEFT JOIN dbo.vwТелефонныеНомера phone ON phone.КодРозетки=socket.КодРозетки
        LEFT JOIN dbo.Сотрудники phoneEmployee ON phoneEmployee.КодСотрудника=phone.КодСотрудника
        LEFT JOIN dbo.vwЛокальнаяСеть network ON network.КодРозетки=socket.КодРозетки
        LEFT JOIN dbo.vwОборудование equipment ON equipment.КодОборудования=network.КодОборудования
        LEFT JOIN dbo.Сотрудники networkEmployee ON networkEmployee.КодСотрудника=network.КодСотрудника
        LEFT JOIN dbo.Сотрудники changed ON changed.КодСотрудника=socket.Изменил
        WHERE socket.КодРасположения=@LocationId;
        """;

    /// <summary>Локальная сеть оборудования расположения.</summary>
    internal const string SELECT_LocationNetwork = """
        SELECT net.КодЛокальнойСети AS Id,             -- код локальной сети
               net.КодОборудования AS EquipmentId,     -- код оборудования
               CONVERT(varchar(100),net.Stack) AS Stack, -- stack
               CONVERT(varchar(100),net.Порт) AS Port,  -- порт
               net.КодРозетки AS SocketId,             -- код розетки
               ISNULL(net.Розетка,'') AS SocketName,   -- розетка
               ISNULL(net.Подключено,'') AS Connected, -- подключено
               ISNULL(net.Примечания,'') AS Notes,     -- примечания
               net.КодСотрудника AS EmployeeId,        -- сотрудник ID
               ISNULL(employee.Сотрудник,'') AS Employee, -- сотрудник
               net.Изменил AS ChangedBy,               -- изменил ID
               ISNULL(changed.Сотрудник,'') AS ChangedByName, -- изменил ФИО
               net.Изменено AS ChangedAt               -- изменено UTC
        FROM dbo.vwЛокальнаяСетьСписок net
        LEFT JOIN dbo.Сотрудники employee ON employee.КодСотрудника=net.КодСотрудника
        LEFT JOIN dbo.Сотрудники changed ON changed.КодСотрудника=net.Изменил
        WHERE net.КодОборудования IN (
            SELECT equipment.КодОборудования FROM dbo.vwОборудование equipment
            JOIN dbo.ОборудованиеРасположение location ON location.КодОборудования=equipment.КодОборудования
            WHERE location.КодРасположения=@LocationId AND equipment.Списано IS NULL
              AND NOT EXISTS(SELECT 1 FROM dbo.ОборудованиеРасположение later
                             WHERE later.КодОборудования=equipment.КодОборудования AND later.От>location.От));
        """;

    /// <summary>Подключённое оборудование всех строк локальной сети без построчных запросов.</summary>
    internal const string SELECT_LocationConnectedEquipment = """
        SELECT net.КодЛокальнойСети AS NetworkId,       -- код строки локальной сети
               equipment.КодОборудования AS EquipmentId, -- код подключённого оборудования
               equipment.СетевоеИмя AS NetworkName       -- сетевое имя из ячейки подключения
        FROM dbo.vwЛокальнаяСетьСписок net
        JOIN dbo.vwОборудование equipment
          ON equipment.СетевоеИмя<>''
         AND CHARINDEX(' '+equipment.СетевоеИмя+' ',
                       ' '+REPLACE(REPLACE(net.Подключено,';',' '),',',' ')+' ')>0
        WHERE net.КодОборудования IN (
            SELECT source.КодОборудования FROM dbo.vwОборудование source
            JOIN dbo.ОборудованиеРасположение location ON location.КодОборудования=source.КодОборудования
            WHERE location.КодРасположения=@LocationId AND source.Списано IS NULL
              AND NOT EXISTS(SELECT 1 FROM dbo.ОборудованиеРасположение later
                             WHERE later.КодОборудования=source.КодОборудования AND later.От>location.От));
        """;

    /// <summary>Сотрудники и принтеры по умолчанию в расположении.</summary>
    internal const string SELECT_LocationEmployees = """
        SELECT workplace.КодСотрудника AS Id,          -- код сотрудника
               employee.Сотрудник AS Employee,         -- сотрудник
               CASE employee.Состояние WHEN 0 THEN 'работает' WHEN 1 THEN 'длительно отсутствует'
                    WHEN 2 THEN 'гость персональный' WHEN 3 THEN 'уволен' WHEN 4 THEN 'гость по гостевой карточке'
                    WHEN 5 THEN 'арендатор' ELSE 'посторонний (бывш.арендатор или гость)' END AS State, -- состояние
               ISNULL(employee.DefaultPrinter,'') AS DefaultPrinter, -- принтер по умолчанию
               printerLocation.КодРасположения AS PrinterLocationId, -- расположение принтера ID
               ISNULL(location.РасположениеPath1,'') AS PrinterLocationPath -- расположение принтера
        FROM dbo.РабочиеМеста workplace
        JOIN dbo.Сотрудники employee ON employee.КодСотрудника=workplace.КодСотрудника
        LEFT JOIN dbo.vwОборудование printer ON printer.СетевоеИмя LIKE '%'+employee.DefaultPrinter AND employee.DefaultPrinter<>''
        LEFT JOIN dbo.ОборудованиеРасположение printerLocation ON printerLocation.КодОборудования=printer.КодОборудования
          AND NOT EXISTS(SELECT 1 FROM dbo.ОборудованиеРасположение later
                         WHERE later.КодОборудования=printer.КодОборудования AND later.От>printerLocation.От)
        LEFT JOIN dbo.vwРасположения location ON location.КодРасположения=printerLocation.КодРасположения
        WHERE workplace.КодРасположения=@LocationId;
        """;

    /// <summary>Оборудование в расположении.</summary>
    internal const string SELECT_LocationEquipment = """
        SELECT equipment.КодОборудования AS Id,        -- код оборудования
               type.ТипОборудования+' '+model.МодельОборудования
                 +ISNULL(' PN:'+NULLIF(model.PN,''),'')
                 +ISNULL(' SN:'+NULLIF(equipment.SN,''),'')
                 +ISNULL(' '+NULLIF(sim.НомерТелефона,''),'')
                 +ISNULL(' ('+NULLIF(equipment.Примечания,'')+')','') AS Equipment, -- оборудование
               ISNULL(equipment.СетевоеИмя,'') AS NetworkName, -- сетевое имя
               ISNULL(location.Примечания,'') AS LocationNotes, -- примечание в расположении
               employee.КодСотрудника AS EmployeeId,   -- сотрудник ID
               ISNULL(employee.Сотрудник,'') AS Employee, -- сотрудник
               CONVERT(bit,CASE WHEN model.КодТипаОборудования<100 THEN 1 ELSE 0 END) AS IsIt -- ИТ оборудование
        FROM dbo.vwОборудование equipment
        JOIN dbo.ОборудованиеРасположение location ON location.КодОборудования=equipment.КодОборудования
        JOIN dbo.МоделиОборудования model ON model.КодМоделиОборудования=equipment.КодМоделиОборудования
        JOIN dbo.ТипыОборудования type ON type.КодТипаОборудования=model.КодТипаОборудования
        LEFT JOIN dbo.ОборудованиеСотрудников responsible ON responsible.КодОборудования=equipment.КодОборудования AND responsible.До IS NULL
        LEFT JOIN dbo.Сотрудники employee ON employee.КодСотрудника=responsible.КодСотрудника
        LEFT JOIN dbo.vwSIMКарты sim ON sim.КодОборудования=equipment.КодОборудования
        WHERE equipment.Списано IS NULL AND location.КодРасположения=@LocationId
          AND NOT EXISTS(SELECT 1 FROM dbo.ОборудованиеРасположение later
                         WHERE later.КодОборудования=equipment.КодОборудования AND later.От>location.От);
        """;

    /// <summary>Лица расположения с проверкой права SELECT.</summary>
    internal const string SELECT_LocationPersons = """
        SELECT person.КодЛица AS Id,                   -- код лица
               customer.Кличка AS Company              -- компания
        FROM dbo.РасположенияЛиц person
        JOIN dbo.ЛицаЗаказчики customer ON customer.КодЛица=person.КодЛица
        WHERE person.КодРасположения=@LocationId
          AND HAS_PERMS_BY_NAME('РасположенияЛиц','OBJECT','select')=1;
        """;

    /// <summary>Число строк связанного списка.</summary>
    internal static string SELECT_LocationGridCount(string sourceSql, string? whereClause = null) =>
        $"SELECT COUNT(*) FROM ({sourceSql}) _src{(string.IsNullOrWhiteSpace(whereClause) ? "" : $" WHERE {whereClause}")};";

    /// <summary>Уникальные значения колонки связанного списка для фильтра по значению.</summary>
    internal static string SELECT_LocationDistinctValues(string sourceSql, string column, string? whereClause, int take) => $"""
        SELECT DISTINCT TOP ({take}) _src.[{column}] AS Value
        FROM ({sourceSql.Trim().TrimEnd(';')}) _src
        {(string.IsNullOrWhiteSpace(whereClause) ? "" : $"WHERE {whereClause}")}
        ORDER BY _src.[{column}];
        """;

    /// <summary>Доступность изменения расположений для UI; окончательную проверку выполняют триггеры.</summary>
    internal const string SELECT_LocationWriteAccess = """
        SELECT CONVERT(bit,ISNULL(HAS_PERMS_BY_NAME('Инвентаризация.dbo.vwРасположения','OBJECT','UPDATE'),0)) AS CanUpdate;
        """;

    /// <summary>Проверка существования родительского расположения.</summary>
    internal const string SELECT_LocationParentExists = """
        SELECT COUNT(*) FROM dbo.Расположения WITH (UPDLOCK,HOLDLOCK) WHERE КодРасположения=@ParentId;
        """;

    /// <summary>Число розеток расположения для проверки допустимости перемещения рабочего места.</summary>
    internal const string SELECT_LocationSocketCount = "SELECT COUNT(*) FROM dbo.Розетки WHERE КодРасположения=@LocationId;";

    /// <summary>Проверка уникальности наименования среди соседних расположений.</summary>
    internal const string SELECT_LocationSiblingDuplicate = """
        SELECT COUNT(*) FROM dbo.Расположения WITH (HOLDLOCK)
        WHERE (Parent=@ParentId OR (Parent IS NULL AND @ParentId IS NULL))
          AND Расположение=@Name AND КодРасположения<>@ExcludeId;
        """;

    /// <summary>Пути родителя для начального заполнения Path0/Path1 новой записи.</summary>
    internal const string SELECT_LocationParentPaths = """
        SELECT РасположениеPath0 AS Path0,РасположениеPath1 AS Path1
        FROM dbo.Расположения WHERE КодРасположения=@ParentId;
        """;

    /// <summary>Создание расположения и возврат его постоянного ключа.</summary>
    internal const string INSERT_Location = """
        INSERT dbo.vwРасположения (Расположение,РабочееМесто,Parent,РасположениеPath0,РасположениеPath1)
        VALUES (@Name,0,@ParentId,@Path0,@Path1);
        SELECT CONVERT(int,SCOPE_IDENTITY());
        """;

    /// <summary>Переименование с проверкой исходного snapshot.</summary>
    internal const string UPDATE_LocationName = """
        UPDATE dbo.vwРасположения SET Расположение=@Name
        WHERE КодРасположения=@Id AND Расположение=@OriginalName
          AND (Parent=@ParentId OR (Parent IS NULL AND @ParentId IS NULL));
        """;

    /// <summary>Переподчинение расположения с проверкой прежнего родителя.</summary>
    internal const string UPDATE_LocationParent = """
        UPDATE dbo.vwРасположения SET Parent=@ParentId
        WHERE КодРасположения=@Id
          AND (Parent=@OriginalParentId OR (Parent IS NULL AND @OriginalParentId IS NULL));
        """;

    /// <summary>Блокирует исходное положение одной ветви до окончания переноса.</summary>
    internal const string LocationUnchanged = """
        SELECT COUNT(*) FROM dbo.vwРасположения WITH (UPDLOCK,HOLDLOCK)
        WHERE КодРасположения=@Id AND L=@L AND R=@R AND ISNULL(Parent,0)=ISNULL(@ParentId,0);
        """;

    /// <summary>Полный порядок одной группы на время перестановки.</summary>
    internal const string LocationOrderSnapshot = """
        SELECT КодРасположения Id, Parent ParentId, L [Left], R [Right]
        FROM dbo.vwРасположения WITH (UPDLOCK,HOLDLOCK)
        WHERE Parent=@ParentId OR (Parent IS NULL AND @ParentId IS NULL)
        ORDER BY L;
        """;

    /// <summary>Проверка непосредственного родителя, вложенности и ширины ветви.</summary>
    internal const string LocationOrderValid = """
        SELECT COUNT(*) FROM dbo.vwРасположения s
        OUTER APPLY (SELECT TOP 1 p.КодРасположения Id FROM dbo.vwРасположения p
                     WHERE p.L<s.L AND p.R>s.R ORDER BY p.L DESC) nearest
        WHERE s.КодРасположения=@Id AND s.R-s.L=@Width
          AND ISNULL(nearest.Id,0)=ISNULL(@ParentId,0) AND ISNULL(s.Parent,0)=ISNULL(@ParentId,0);
        """;

    /// <summary>Изменение порядка расположения по алгоритму legacy с обменом L при движении вниз.</summary>
    internal const string UPDATE_LocationOrder = """
        DECLARE @TargetId int;
        SELECT @TargetId=КодРасположения FROM dbo.vwРасположения
        WHERE L=@NewL AND (Parent=@ParentId OR (Parent IS NULL AND @ParentId IS NULL));
        UPDATE dbo.vwРасположения SET L=@NewL
        WHERE КодРасположения=@Id AND L=@OldL
          AND (Parent=@ParentId OR (Parent IS NULL AND @ParentId IS NULL));
        IF @OldL<@NewL AND @TargetId IS NOT NULL
            UPDATE dbo.vwРасположения SET L=@OldL WHERE КодРасположения=@TargetId;
        """;

    /// <summary>Закрытие или открытие расположения.</summary>
    internal const string UPDATE_LocationClosed = "UPDATE dbo.vwРасположения SET Закрыто=@Closed WHERE КодРасположения=@Id;";

    /// <summary>Изменение типа рабочего места.</summary>
    internal const string UPDATE_LocationWorkPlace = "UPDATE dbo.vwРасположения SET РабочееМесто=@WorkPlace WHERE КодРасположения=@Id;";

    /// <summary>Изменение признака офиса или серверной.</summary>
    internal const string UPDATE_LocationOffice = "UPDATE dbo.vwРасположения SET Офис=@Office WHERE КодРасположения=@Id;";

    /// <summary>Проверка допустимой территории для расположения.</summary>
    internal const string SELECT_LocationTerritoryAllowed = """
        SELECT COUNT(*) FROM dbo.Территории WHERE КодТерритории=@TerritoryId AND КодТТерритории IN (1,2,3,4,5);
        """;

    /// <summary>Изменение территории расположения.</summary>
    internal const string UPDATE_LocationTerritory = "UPDATE dbo.vwРасположения SET КодТерритории=@TerritoryId WHERE КодРасположения=@Id;";

    /// <summary>Карточка розетки по идентификатору.</summary>
    internal const string SELECT_LocationSocketById = """
        SELECT КодРозетки AS Id,                 -- код розетки
               КодРасположения AS LocationId,    -- расположение
               Розетка AS Name,                  -- наименование
               CONVERT(bit,Работает) AS IsActive, -- работает
               ISNULL(Примечание,'') AS Notes,   -- примечание
               vwРозетки.Изменил AS ChangedBy,             -- изменил ID
               Сотрудники.Сотрудник AS ChangedByName, -- изменил ФИО
               vwРозетки.Изменено AS ChangedAt             -- изменено UTC
        FROM dbo.vwРозетки
        LEFT JOIN dbo.Сотрудники ON Сотрудники.КодСотрудника=vwРозетки.Изменил
        WHERE КодРозетки=@Id;
        """;

    /// <summary>Подключения розетки для read-only поля.</summary>
    internal const string SELECT_LocationSocketConnection = """
        SELECT socket.КодРозетки AS Id, socket.Розетка AS SocketName, CONVERT(bit,socket.Работает) AS IsActive,
               ISNULL(socket.Примечание,'') AS Notes,
               phone.КодТелефонногоНомера AS PhoneId, ISNULL(phone.ПолныйНомер,'') AS PhoneNumber,
               phoneEmployee.КодСотрудника AS PhoneEmployeeId, ISNULL(phoneEmployee.Сотрудник,'') AS PhoneEmployee,
               ISNULL(phone.Подключено,'') AS PhoneConnected,
               network.КодЛокальнойСети AS NetworkId,
               ISNULL(equipment.СетевоеИмя+'_'+CONVERT(varchar,network.Порт),'') AS NetworkNamePort,
               networkEmployee.КодСотрудника AS NetworkEmployeeId, ISNULL(networkEmployee.Сотрудник,'') AS NetworkEmployee,
               ISNULL(network.Подключено,'') AS NetworkConnected,
               socket.Изменил AS ChangedBy, ISNULL(changed.Сотрудник,'') AS ChangedByName, socket.Изменено AS ChangedAt
        FROM dbo.vwРозетки socket
        LEFT JOIN dbo.vwТелефонныеНомера phone ON phone.КодРозетки=socket.КодРозетки
        LEFT JOIN dbo.Сотрудники phoneEmployee ON phoneEmployee.КодСотрудника=phone.КодСотрудника
        LEFT JOIN dbo.vwЛокальнаяСеть network ON network.КодРозетки=socket.КодРозетки
        LEFT JOIN dbo.vwОборудование equipment ON equipment.КодОборудования=network.КодОборудования
        LEFT JOIN dbo.Сотрудники networkEmployee ON networkEmployee.КодСотрудника=network.КодСотрудника
        LEFT JOIN dbo.Сотрудники changed ON changed.КодСотрудника=socket.Изменил
        WHERE socket.КодРозетки=@Id;
        """;

    /// <summary>Допустимые расположения для перемещения розетки.</summary>
    public const string SELECT_LocationMoveDestinations = """
        SELECT TOP (@LimitPlusOne) КодРасположения AS Id, -- код расположения
               РасположениеPath1 AS Name                 -- полный путь
        FROM dbo.vwРасположения
        WHERE РабочееМесто IN (0,1,2,3,4,5) AND Закрыто=0
          AND (@Search='' OR Расположение LIKE '%'+@Search+'%' OR РасположениеPath1 LIKE '%'+@Search+'%')
        ORDER BY L;
        """;

    /// <summary>Расположение для перемещения по коду.</summary>
    public const string SELECT_LocationMoveDestinationById = """
        SELECT КодРасположения AS Id, РасположениеPath1 AS Name
        FROM dbo.vwРасположения WHERE КодРасположения=@Id;
        """;

    /// <summary>Проверка допустимого расположения для перемещения.</summary>
    internal const string SELECT_LocationMoveDestinationAllowed = """
        SELECT COUNT(*) FROM dbo.vwРасположения
        WHERE КодРасположения=@LocationId AND РабочееМесто IN (0,1,2,3,4,5) AND Закрыто=0;
        """;

    /// <summary>Создание розетки и возврат постоянного ключа.</summary>
    internal const string INSERT_LocationSocket = """
        INSERT dbo.vwРозетки (КодРасположения,Розетка,Работает,Примечание)
        VALUES (@LocationId,@Name,@IsActive,@Notes);
        SELECT CONVERT(int,SCOPE_IDENTITY());
        """;

    /// <summary>Изменение розетки с проверкой исходного snapshot.</summary>
    internal const string UPDATE_LocationSocket = """
        UPDATE dbo.vwРозетки
        SET Розетка=@Name,Работает=@IsActive,Примечание=@Notes
        WHERE КодРозетки=@Id AND КодРасположения=@OriginalLocationId
          AND Розетка=@OriginalName AND Работает=@OriginalIsActive AND ISNULL(Примечание,'')=@OriginalNotes;
        """;

    /// <summary>Перемещение розетки после подтверждённого INSERT/UPDATE.</summary>
    internal const string MOVE_LocationSocket = "UPDATE dbo.vwРозетки SET КодРасположения=@LocationId WHERE КодРозетки=@Id;";

    /// <summary>Удаление розетки.</summary>
    internal const string DELETE_LocationSocket = "DELETE dbo.vwРозетки WHERE КодРозетки=@Id;";

    /// <summary>Проверка, что розетка не подключена и может быть возвращена.</summary>
    internal const string SELECT_LocationSocketCanChoose = """
        SELECT COUNT(*) FROM dbo.vwРозетки socket
        WHERE socket.КодРозетки=@Id
          AND NOT EXISTS(SELECT 1 FROM dbo.vwТелефонныеНомера phone WHERE phone.КодРозетки=socket.КодРозетки)
          AND NOT EXISTS(SELECT 1 FROM dbo.vwЛокальнаяСеть network WHERE network.КодРозетки=socket.КодРозетки);
        """;

    #endregion

    #region ElectronicDocuments

    /// <summary>Справочник типа, физические привязки и права его процедур. Актора уже определил DS_user.</summary>
    internal const string DocumentMetadata = """
        ;WITH numbering AS (
            SELECT t.КодТипаДокумента, t.ТипАвтогенерацииНомера, t.АлгоритмАвтогенерацииНомера
            FROM dbo.ТипыДокументов t WHERE t.КодТипаДокумента=@Type
            UNION ALL
            SELECT p.КодТипаДокумента, p.ТипАвтогенерацииНомера, p.АлгоритмАвтогенерацииНомера
            FROM numbering n JOIN dbo.ТипыДокументов p ON n.ТипАвтогенерацииНомера=p.КодТипаДокумента
            WHERE n.ТипАвтогенерацииНомера NOT IN (0,1,2)
        )
        SELECT t.КодТипаДокумента AS Code, t.ТипДокумента AS Title, t.TypeDoc AS EnglishTitle, -- тип формы
               n.ТипАвтогенерацииНомера AS NumberMode, n.АлгоритмАвтогенерацииНомера AS NumberAlgorithm,
               t.NameExist AS HasName, t.АвтоДата AS AutoDate, t.УсловиеПохожести AS Similarity,
               t.СоздаватьЗащищеным AS CreateProtected, t.ТипОтвета AS ResponseType, t.HelpURL AS Help,
               HAS_PERMS_BY_NAME('dbo.sp_ДокументыДанные_InsUpd','OBJECT','EXECUTE') AS CanWrite,
               HAS_PERMS_BY_NAME('dbo.sp_СозданиеНомераДокумента','OBJECT','EXECUTE') AS CanNumber,
               HAS_PERMS_BY_NAME('dbo.sp_ПохожиеДокументы','OBJECT','EXECUTE') AS CanCompare,
               HAS_PERMS_BY_NAME('dbo.vwДокументы','OBJECT','UPDATE') AS CanDescribe,
               HAS_PERMS_BY_NAME('dbo.vwДокументыДанные','OBJECT','DELETE') AS CanRemove,
               CONVERT(date,GETUTCDATE()) AS Today -- дата создания по процедуре архива
        FROM dbo.ТипыДокументов t CROSS JOIN numbering n
        WHERE t.КодТипаДокумента=@Type AND t.НаличиеФормы>=1 AND n.ТипАвтогенерацииНомера IN (0,1,2)
          AND EXISTS (SELECT 1 FROM Инвентаризация.dbo.Сотрудники u WHERE u.КодСотрудника=@Actor AND u.SID=SUSER_SID())
        OPTION (MAXRECURSION 32);
        SELECT КодПоляДокумента AS Id, КодТипаДокумента AS DocumentType, КолонкаТаблицы AS [Column],
               КодТипаПоля AS Kind, Обязательность AS Required, ЧислоДесятичныхЗнаков AS Scale,
               Рассчетное AS Calculated, МножественныйВыбор AS Multiple, ПолеДокумента AS Label,
               ПорядокПоляДокумента AS [Order] -- без команд и адресов из метаданных
        FROM dbo.ПоляДокументов WHERE КодТипаДокумента=@Type ORDER BY ПорядокПоляДокумента,КодПоляДокумента;
        """;

    /// <summary>Карточка, тело, лица, обе стороны ссылок, изображения и факты подписания. Имена — только из списка адаптера.</summary>
    internal static string DocumentRead(bool forWrite)
    {
        var hint=forWrite ? "WITH(UPDLOCK,HOLDLOCK)" : "";
        var columns=string.Join(",",Documents.DocumentValues.Names.Order(StringComparer.Ordinal).Select(x=>$"v.[{x}]"));
        return $"""
            SELECT h.КодДокумента AS Id, h.КодТипаДокумента AS [Type], h.НазваниеДокумента AS Name,
                   h.НомерДокумента AS Number, h.ДатаДокумента AS [Date], h.Описание AS Description,
                   h.Защищен AS Protected, h.Изменено AS ChangedAt, h.Изменил AS ChangedBy,
                   CASE WHEN EXISTS (SELECT 1 FROM dbo.vwИзображенияДокументов WHERE КодДокумента=@Id
                       AND КодПечатнойФормы IS NOT NULL) THEN 1 ELSE 0 END AS Printed,
                   CASE WHEN EXISTS (SELECT 1 FROM dbo.vwСвязиДокументов WHERE КодДокументаОснования=@Id)
                       THEN 1 ELSE 0 END AS HasChildren, -- зависимые документы
                   CASE WHEN EXISTS (SELECT 1 FROM dbo.БухПараметрыДокумента WHERE КодДокумента=@Id) OR
                       EXISTS (SELECT 1 FROM dbo.БухПараметрыДоговоров WHERE КодДокумента=@Id)
                       THEN 1 ELSE 0 END AS Exported
            FROM dbo.vwДокументы h {hint} WHERE h.КодДокумента=@Id AND h.КодТипаДокумента=@Type;
            SELECT v.Изменено AS BodyVersion, {columns} -- все колонки, включая скрытые
            FROM dbo.vwДокументыДанные v {hint} WHERE v.КодДокумента=@Id;
            SELECT КодЛица AS Id, Положение AS [Position] FROM dbo.vwЛицаДокументов
            WHERE КодДокумента=@Id AND КодЛица>0 ORDER BY КодЛица,Положение;
            SELECT s.КодСвязиДокументов AS Id, s.КодПоляДокумента AS FieldId, s.КодДокументаОснования AS BasisId,
                   ISNULL(b.КодТипаДокумента,0) AS BasisType, s.КодДокументаВытекающего AS ChildId,
                   s.ПорядокОснования AS BasisOrder, s.ПорядокВытекающего AS ChildOrder,
                   s.Изменено AS ChangedAt, s.Изменил AS ChangedBy
            FROM dbo.vwСвязиДокументов s LEFT JOIN dbo.vwДокументы b ON b.КодДокумента=s.КодДокументаОснования
            WHERE s.КодДокументаВытекающего=@Id ORDER BY s.КодСвязиДокументов;
            SELECT КодИзображенияДокумента FROM dbo.vwИзображенияДокументов WHERE КодДокумента=@Id ORDER BY КодИзображенияДокумента;
            SELECT КодПодписиДокумента AS Id, КодДокумента AS DocumentId, КодИзображенияДокумента AS ImageId,
                   КодСотрудника AS Actor, КодСотрудникаЗА AS EmployeeFor, Дата AS AtUtc, ТипПодписи AS Kind
            FROM dbo.ПодписиДокументов {hint} WHERE КодДокумента=@Id AND КодИзображенияДокумента IS NULL
            ORDER BY КодПодписиДокумента;
            """;
    }

    /// <summary>Малое чтение видимости для присутствия, без загрузки реквизитов и без предоставления прав на команды.</summary>
    internal const string DocumentPresence = """
        SELECT CASE WHEN HAS_PERMS_BY_NAME('dbo.sp_ДокументыДанные_InsUpd','OBJECT','EXECUTE')=1
          AND HAS_PERMS_BY_NAME('dbo.sp_ПохожиеДокументы','OBJECT','EXECUTE')=1
          AND NOT EXISTS (SELECT 1 FROM dbo.ПодписиДокументов s
              WHERE s.КодДокумента=d.КодДокумента AND s.КодИзображенияДокумента IS NULL)
          THEN 1 ELSE 0 END AS Editable
        FROM dbo.vwДокументы d
        WHERE d.КодДокумента=@Id AND d.КодТипаДокумента=@Type
          AND (@HasForm=0 OR EXISTS (SELECT 1 FROM dbo.vwДокументыДанные WHERE КодДокумента=@Id))
          AND EXISTS(SELECT 1 FROM Инвентаризация.dbo.Сотрудники u WHERE u.КодСотрудника=@Actor AND u.SID=SUSER_SID());
        """;

    /// <summary>Фактические варианты «ЗА» текущего сотрудника. Только DS_user.</summary>
    internal const string DocumentRepresentatives = """
        SELECT DISTINCT s.КодСотрудника AS Id, s.Сотрудник AS Name -- сотрудник, а не физлицо
        FROM dbo.fn_ТекущийСотрудник() f JOIN dbo.Сотрудники s ON f.КодСотрудника=s.КодСотрудника
        WHERE EXISTS(SELECT 1 FROM dbo.Сотрудники WHERE КодСотрудника=@Actor AND SID=SUSER_SID()) ORDER BY Id;
        """;

    /// <summary>Уточнение прав добавления ровно в выбранную видимую карточку.</summary>
    internal const string DocumentSimilarVisible = """
        SELECT d.КодДокумента AS Id, d.Изменено AS ChangedAt, -- ключ и версия
               d.НазваниеДокумента AS Name, d.НомерДокумента AS Number, d.ДатаДокумента AS [Date],
               CASE WHEN EXISTS (SELECT 1 FROM dbo.vwДокументыДанные WHERE КодДокумента=d.КодДокумента)
                 OR EXISTS (SELECT 1 FROM dbo.ПодписиДокументов
                     WHERE КодДокумента=d.КодДокумента AND КодИзображенияДокумента IS NULL)
                 OR (EXISTS (SELECT 1 FROM dbo.vwСвязиДокументов WHERE КодДокументаОснования=d.КодДокумента)
                  AND (EXISTS (SELECT 1 FROM dbo.БухПараметрыДокумента WHERE КодДокумента=d.КодДокумента)
                    OR EXISTS (SELECT 1 FROM dbo.БухПараметрыДоговоров WHERE КодДокумента=d.КодДокумента)))
                 THEN 0 ELSE 1 END AS CanAttach
        FROM dbo.vwДокументы d WHERE d.КодДокумента IN @Ids AND d.КодТипаДокумента=@Type
          AND d.КодДокумента<>@Id AND EXISTS(SELECT 1 FROM Инвентаризация.dbo.Сотрудники u
              WHERE u.SID=SUSER_SID() AND u.КодСотрудника=@Actor) ORDER BY d.КодДокумента;
        """;

    /// <summary>Метаданные типа перед повторной проверкой и записью связи.</summary>
    internal const string DocumentCheckBasis = """
        SELECT COUNT(*) FROM dbo.vwДокументы d
        JOIN dbo.СвязиТиповДокументов l ON l.КодТипаДокументаОснования=d.КодТипаДокумента
        WHERE d.КодДокумента=@Basis AND d.КодТипаДокумента=@BasisType AND l.КодПоляДокумента=@Field
          AND l.КодТипаДокументаВытекающего=@Type AND l.ЗапретИзмененияОснования=0;
        """;

    /// <summary>Удаление только проверенной связи из исходного набора.</summary>
    internal const string DocumentDeleteLink = """
        DELETE p FROM dbo.vwСвязиДокументовПорядок p
        WHERE p.КодСвязиДокументов=@Id AND EXISTS
        (SELECT 1 FROM dbo.vwСвязиДокументов s WHERE s.КодСвязиДокументов=@Id AND (s.КодПоляДокумента=@Field OR @Field IS NULL AND s.КодПоляДокумента IS NULL)
          AND s.КодДокументаОснования=@Basis AND s.КодДокументаВытекающего=@Child AND s.Изменено=@Stamp);
        """;

    /// <summary>Самостоятельное описание архива.</summary>
    internal const string DocumentDescription = """
        UPDATE dbo.vwДокументы SET Описание=@Text
        WHERE КодДокумента=@Id AND КодТипаДокумента=@Type AND Изменено=@Stamp;
        """;

    /// <summary>Подписание именно ЭФ. Нет операции над подписью изображения.</summary>
    internal const string DocumentSign = """
        INSERT dbo.ПодписиДокументов(КодДокумента,КодСотрудника,КодСотрудникаЗА,Дата,ТипПодписи)
        SELECT @Id,@Actor,@Represented,GETUTCDATE(),@Kind
        WHERE EXISTS (SELECT 1 FROM Инвентаризация.dbo.fn_ТекущийСотрудник() WHERE КодСотрудника=@Represented)
          AND EXISTS (SELECT 1 FROM Инвентаризация.dbo.Сотрудники WHERE SID=SUSER_SID() AND КодСотрудника=@Actor)
          AND EXISTS (SELECT 1 FROM dbo.vwДокументыДанные WHERE КодДокумента=@Id);
        """;

    /// <summary>Проверенная строка, владелец, представляемый и область. Без массового снятия.</summary>
    internal const string DocumentRevoke = """
        DELETE dbo.ПодписиДокументов WHERE КодПодписиДокумента=@Sign AND КодДокумента=@Id
          AND КодИзображенияДокумента IS NULL AND КодСотрудника=@Signer
          AND КодСотрудникаЗА=@Represented AND ТипПодписи=@Kind AND Дата=@Stamp;
        """;

    /// <summary>Только чтение финансовых последствий.</summary>
    internal const string DocumentFinances = """
        SELECT КодТранзакции FROM dbo.vwТранзакции WHERE КодДокументаПодтверждения=@Id ORDER BY КодТранзакции;
        """;

    /// <summary>Текст результата для актора. Не является отправкой сообщения.</summary>
    internal const string DocumentSignMessage = """
        SELECT TOP (1) CASE @Language WHEN 'ru' THEN ТекстСообщения WHEN 'et' THEN ТекстСообщенияEt
                    ELSE ТекстСообщенияEn END AS Message -- приоритет личной настройки
        FROM dbo.ТипыДокументовСообщенияПодписи
        WHERE КодСотрудника IN (0,@Actor) AND КодТипаДокумента=@Type AND ТипПодписи=@Kind
        ORDER BY КодСотрудника DESC;
        """;

    /// <summary>Создание и изменение документа. Отдельный параметр рабочего списка намеренно пропущен.</summary>
    internal const string SP_DocumentSave = "dbo.sp_ДокументыДанные_InsUpd";
    /// <summary>Номер документа, RETURN.</summary>
    internal const string SP_DocumentNumber = "dbo.sp_СозданиеНомераДокумента";
    /// <summary>Поиск совпадений.</summary>
    internal const string SP_DocumentSimilar = "dbo.sp_ПохожиеДокументы";
    /// <summary>Связь по конкретному полю.</summary>
    internal const string SP_DocumentLink = "dbo.sp_MakeDocsLink";
    /// <summary>Доступные текущему пользователю сообщения для печати.</summary>
    internal const string SP_DocumentMessages = "dbo.sp_Сообщения";

    /// <summary>Подписи формы по кадровому контексту.</summary>
    internal const string SP_DocumentSigns = "dbo.sp_ПодписиДокумента";

    #endregion

    #region VacationDirectory

    /// <summary>Сотрудник и основная должность. DS_user, ограничения до TOP.</summary>
    internal const string VacationWorkers = """
        SELECT TOP (@Limit) e.КодСотрудника AS Id,
               CASE WHEN @Ru=1 THEN e.Сотрудник ELSE COALESCE(NULLIF(e.Employee,''),e.Сотрудник) END AS Name,
               CASE WHEN @Ru=1 THEN e.ФИО ELSE COALESCE(NULLIF(e.FIO,''),e.ФИО) END AS ShortName,
               e.КодЛица AS PersonId, e.Состояние AS Status, e.Пол AS Sex,
               (SELECT CASE WHEN COUNT(*)=1 THEN MIN(post.КодЛица) END
                  FROM dbo.vwДолжности post WHERE post.КодСотрудника=e.КодСотрудника AND post.Совместитель=0) AS EmployerId
        FROM dbo.Сотрудники e
        WHERE EXISTS(SELECT 1 FROM dbo.Сотрудники u WHERE u.КодСотрудника=@Actor AND u.SID=SUSER_SID())
          AND (@Id IS NULL OR e.КодСотрудника=@Id)
          AND (@Historical=1 OR (e.Состояние BETWEEN 0 AND 2
             AND (@Deputy=1 OR (e.КодЛица IS NOT NULL OR e.Состояние<>0)
                AND (@Company IS NULL OR e.КодЛицаЗаказчика=@Company))
             AND (@Deputy=0 OR e.Login<>'' OR EXISTS (
                SELECT 1 FROM dbo.Сотрудники x WHERE x.КодОбщегоСотрудника=e.КодСотрудника AND x.Login<>''))))
          AND (@Search='' OR CHARINDEX(@Search,e.Сотрудник)>0 OR CHARINDEX(@Search,e.Employee)>0
               OR CONVERT(nvarchar(12),e.КодСотрудника)=@Search)
        ORDER BY CASE WHEN @Deputy=1 AND EXISTS(SELECT 1 FROM dbo.vwКоллегиПодчинённые k
                     WHERE k.КодСотрудника=e.КодСотрудника) THEN 0 ELSE 1 END,Name,e.КодСотрудника;
        """;

    /// <summary>Режимы PersonLinkType 2 и 3 — направления одной связи первого типа. DS_person.</summary>
    internal const string VacationPersons = """
        SELECT TOP (@Limit) p.КодЛица AS Id, p.Кличка AS Name, p.КодТерритории AS RegionId
        FROM dbo.vwЛица p
        WHERE p.ТипЛица=@PersonType AND (@Id IS NULL OR p.КодЛица=@Id)
          AND EXISTS(SELECT 1 FROM Инвентаризация.dbo.Сотрудники u WHERE u.КодСотрудника=@Actor AND u.SID=SUSER_SID())
          AND (@Historical=1 OR ((p.ДатаКонца IS NULL OR p.ДатаКонца>@Date)
            AND EXISTS(SELECT 1 FROM dbo.fn_ДействующиеЛица(@Date) f WHERE f.КодЛица=p.КодЛица)
            AND (@Link IS NULL OR EXISTS (SELECT 1 FROM dbo.vwСвязиЛиц link
                WHERE link.КодТипаСвязиЛиц=@Employment AND link.От<=@Date AND link.До>@Date
                AND ((@Manager=0 AND link.КодЛицаРодителя=p.КодЛица AND link.КодЛицаПотомка=@Link)
                  OR (@Manager=1 AND link.КодЛицаПотомка=p.КодЛица AND link.КодЛицаРодителя=@Link AND link.Параметр=1))))))
          AND (@Search='' OR CHARINDEX(@Search,p.Кличка)>0 OR CHARINDEX(@Search,p.НазваниеRL)>0
               OR CONVERT(nvarchar(12),p.КодЛица)=@Search)
        ORDER BY p.Кличка,p.КодЛица;
        """;

    /// <summary>Список видов в DS_resource. Длинная и краткая подписи имеют разное назначение.</summary>
    internal const string VacationKinds = """
        SELECT TOP (@Limit) v.КодВидаОтпуска AS Id,
               CASE WHEN @Ru=1 THEN v.ВидОтпуска+ISNULL(' ['+NULLIF(v.Примечание,'')+']','')
                    ELSE v.ВидОтпускаLat END AS Name,
               CASE WHEN @Ru=1 THEN v.КраткоеНазвание ELSE v.КраткоеНазваниеLat END AS ShortName
        FROM dbo.ВидыОтпуска v
        WHERE EXISTS(SELECT 1 FROM Инвентаризация.dbo.Сотрудники u WHERE u.КодСотрудника=@Actor AND u.SID=SUSER_SID())
          AND (@Id IS NULL OR v.КодВидаОтпуска=@Id)
          AND (@Historical=1 OR @AllowMaternity=1 OR v.КодВидаОтпуска<>@Maternity)
          AND (@Search='' OR CHARINDEX(@Search,v.ВидОтпуска)>0 OR CHARINDEX(@Search,v.ВидОтпускаLat)>0
               OR CHARINDEX(@Search,v.КраткоеНазвание)>0 OR CONVERT(nvarchar(12),v.КодВидаОтпуска)=@Search)
        ORDER BY v.КодВидаОтпуска;
        """;

    /// <summary>Сопоставление сотрудника и организации со штатным расписанием, DS_user.</summary>
    internal const string VacationStaff = """
        SELECT COUNT(*) FROM dbo.vwДолжности p
        WHERE p.КодСотрудника=@Employee AND p.КодЛица=@Company
          AND EXISTS(SELECT 1 FROM dbo.Сотрудники WHERE КодСотрудника=@Actor AND SID=SUSER_SID());
        """;

    /// <summary>Дата действия лиц и первой подписи в организации. Не является разрешением на подпись ЭФ.</summary>
    internal const string VacationChecks = """
        ;WITH active AS (SELECT p.КодЛица AS Id FROM dbo.vwЛица p
              WHERE EXISTS(SELECT 1 FROM dbo.fn_ДействующиеЛица(@Date) f WHERE f.КодЛица=p.КодЛица)
                AND (p.ДатаКонца IS NULL OR p.ДатаКонца>@Date))
        SELECT CASE WHEN EXISTS(SELECT 1 FROM active WHERE Id=@Person) THEN 1 ELSE 0 END AS WorkerValid,
               CASE WHEN EXISTS(SELECT 1 FROM active WHERE Id=@Company) THEN 1 ELSE 0 END AS CompanyValid,
               CASE WHEN EXISTS(SELECT 1 FROM active WHERE Id=@Director) THEN 1 ELSE 0 END AS DirectorValid,
               CASE WHEN EXISTS(SELECT 1 FROM dbo.vwСвязиЛиц WHERE КодЛицаРодителя=@Company
                    AND КодЛицаПотомка=@Director AND Параметр=1 AND От<=@Date AND До>@Date)
                    THEN 1 ELSE 0 END AS FirstSignature
        WHERE EXISTS(SELECT 1 FROM Инвентаризация.dbo.Сотрудники WHERE КодСотрудника=@Actor AND SID=SUSER_SID());
        """;

    /// <summary>Только праздники области и её предков, без повторного вычитания одной даты.</summary>
    internal const string VacationHolidays = """
        IF NOT EXISTS(SELECT 1 FROM dbo.Территории WHERE КодТерритории=@Region)
        BEGIN RAISERROR(N'Не найдена территория календаря.',16,1); RETURN; END;
        SELECT DISTINCT p.Дата FROM dbo.Праздники p
        JOIN dbo.Территории ancestor ON ancestor.КодТерритории=p.КодТерритории
        JOIN dbo.Территории home ON home.КодТерритории=@Region AND ancestor.L<=home.L AND ancestor.R>=home.R
        WHERE p.Праздник=1 AND p.Дата>=@First AND p.Дата<@Until;
        """;

    /// <summary>Один серверный вызов для поиска дня выхода, включая перенесённые рабочие дни.</summary>
    internal const string VacationWorkday = """
        DECLARE @day datetime, @n int, @worked int;
        SELECT @day=@First,@n=0;
        IF NOT EXISTS(SELECT 1 FROM dbo.Территории WHERE КодТерритории=@Region)
        BEGIN RAISERROR(N'Не найдена территория календаря.',16,1); RETURN; END;
        WHILE @n<366
        BEGIN
            SET @worked=dbo.fn_РабочиеДни(@day,DATEADD(day,1,@day),@Region);
            IF @worked IS NULL OR @worked<0
            BEGIN RAISERROR(N'Нет результата расчёта рабочего дня.',16,1); RETURN; END;
            IF @worked>0 BREAK;
            SELECT @day=DATEADD(day,1,@day),@n=@n+1;
        END;
        SELECT CASE WHEN @n<366 THEN @day END AS FirstWorkday;
        """;

    /// <summary>Должности и физическое лицо непосредственного руководителя. DS_user.</summary>
    internal const string VacationPrintPosts = """
        DECLARE @Supervisor int;
        SET @Supervisor=dbo.fn_НепосредственныйРуководитель(@Employee);
        SELECT (SELECT TOP 1 Должность FROM dbo.vwДолжности WHERE КодСотрудника=@Employee AND КодЛица=@Company
                ORDER BY Совместитель,КодДолжности) AS EmployeePost,
               s.КодЛица AS SupervisorPerson,s.ФИО AS Supervisor,
               (SELECT TOP 1 Должность FROM dbo.vwДолжности WHERE КодСотрудника=@Supervisor AND КодЛица=@Company
                ORDER BY Совместитель,КодДолжности) AS SupervisorPost
        FROM dbo.Сотрудники u LEFT JOIN dbo.Сотрудники s ON s.КодСотрудника=@Supervisor
        WHERE u.КодСотрудника=@Actor AND u.SID=SUSER_SID();
        """;

    /// <summary>Печатный бланк. Карточка и связь на дату документа, склонение только при однозначном результате.</summary>
    internal const string VacationPrintNames = """
        DECLARE @last nvarchar(100), @initials nvarchar(12), @post nvarchar(300), @to nvarchar(100), @title nvarchar(300);
        SELECT @last=ФамилияРус,@initials=UPPER(ISNULL(LEFT(NULLIF(ИмяРус,''),1)+'.','')+ISNULL(LEFT(NULLIF(ОтчествоРус,''),1)+'.',''))
        FROM dbo.vwКарточкиФизЛиц WHERE КодЛица=@Director AND От<=@Date AND @Date<До;
        IF @@ROWCOUNT=1 AND NULLIF(@last,'') IS NOT NULL EXEC dbo.sp_ФамилияВДательномПадеже @last,1,@to OUT;
        SELECT @post=Описание FROM dbo.vwСвязиЛиц WHERE Параметр=1 AND КодЛицаРодителя=@Company
            AND КодЛицаПотомка=@Director AND От<=@Date AND @Date<До;
        IF @@ROWCOUNT=1 AND NULLIF(@post,'') IS NOT NULL EXEC dbo.sp_ДолжностьВДательномПадеже @post,@title OUT;
        SELECT (SELECT TOP 1 COALESCE(NULLIF(КраткоеНазваниеРус,''),КраткоеНазваниеЛат)
                FROM dbo.vwКарточкиЮрЛиц WHERE КодЛица=@Company AND От<=@Date AND @Date<До ORDER BY От DESC) AS Company,
             COALESCE(NULLIF(@to,'')+' '+@initials,p.Кличка) AS Director,@title AS DirectorPost
        FROM Инвентаризация.dbo.Сотрудники u LEFT JOIN dbo.vwЛица p ON p.КодЛица=@Director
        WHERE u.КодСотрудника=@Actor AND u.SID=SUSER_SID();
        """;

    #endregion

    #region VacationReplacements

    /// <summary>Проверка подчинённости и сознательного выполнения от текущего сотрудника в DS_user.</summary>
    internal const string VacationReplacementScope = """
        SELECT CASE WHEN EXISTS(
            SELECT 1 FROM dbo.Сотрудники s WHERE s.КодСотрудника=@Employee
              AND EXISTS(SELECT 1 FROM dbo.fn_Подчинённые() a
                WHERE a.КодСотрудника IN (s.КодСотрудника,s.КодНепосредственногоРуководителя)))
            THEN 1 ELSE 0 END AS CanChange,
            CONVERT(date,GETUTCDATE()) AS Today -- используется также в триггере замещений
        FROM dbo.Сотрудники u WHERE u.КодСотрудника=@Actor AND u.SID=SUSER_SID();
        """;

    /// <summary>История замещений по одному документу, в том числе при недоступном имени.</summary>
    internal const string VacationReplacementRows = """
        SELECT r.КодЗамещенияСотрудников AS Id, r.КодДокумента AS DocumentId,
               r.КодСотрудникаЗамещаемого AS EmployeeId, r.КодСотрудникаЗамещающего AS DeputyId,
               s.Сотрудник AS Name, r.От AS [First], r.До AS Until, -- исключительная граница БД
               r.Примечания AS Notes, r.Изменено AS ChangedAt
        FROM dbo.ЗамещенияСотрудников r LEFT JOIN dbo.Сотрудники s ON s.КодСотрудника=r.КодСотрудникаЗамещающего
        WHERE r.КодДокумента=@Document AND @Document>0 AND EXISTS(
            SELECT 1 FROM dbo.Сотрудники a WHERE a.КодСотрудника=@Actor AND a.SID=SUSER_SID())
        ORDER BY s.Сотрудник,r.От,r.До,r.КодЗамещенияСотрудников;
        """;

    /// <summary>Проверка версии и фактического владельца под блокировкой до DML.</summary>
    internal const string VacationReplacementOriginal = """
        SELECT COUNT(*) FROM dbo.ЗамещенияСотрудников WITH(UPDLOCK,HOLDLOCK)
        WHERE КодЗамещенияСотрудников=@Id AND КодДокумента=@Document AND КодСотрудникаЗамещаемого=@Employee
          AND КодСотрудникаЗамещающего=@Deputy AND Изменено=@Stamp AND От=@OldStart AND До=@OldUntil AND Примечания=@Note;
        """;

    /// <summary>Первичный ключ новой записи не извлекается через IDENTITY за границей INSTEAD OF.</summary>
    internal const string VacationReplacementAllowed = """
        SELECT CASE WHEN EXISTS (
            SELECT 1 FROM dbo.Сотрудники s WHERE s.КодСотрудника=@Deputy AND s.Состояние BETWEEN 0 AND 2
             AND (s.Login<>'' OR EXISTS(SELECT 1 FROM dbo.Сотрудники x
                WHERE x.КодОбщегоСотрудника=s.КодСотрудника AND x.Login<>'')))
          AND NOT EXISTS (
            SELECT 1 FROM dbo.ЗамещенияСотрудников WITH(UPDLOCK,HOLDLOCK)
            WHERE КодСотрудникаЗамещаемого=@Employee AND КодСотрудникаЗамещающего=@Deputy
              AND (@Id IS NULL OR КодЗамещенияСотрудников<>@Id) AND От<@Until AND До>@Start)
          THEN 1 ELSE 0 END;
        """;

    /// <summary>Одна новая строка с подтверждённым постоянным ID архива.</summary>
    internal const string VacationReplacementInsert = """
        INSERT dbo.ЗамещенияСотрудников(КодДокумента,КодСотрудникаЗамещаемого,КодСотрудникаЗамещающего,От,До,Примечания)
        VALUES (@Document,@Employee,@Deputy,@Start,@Until,@Note);
        """;

    /// <summary>Изменяются только допустимые границы. Сотрудник и причина остаются прежними.</summary>
    internal const string VacationReplacementUpdate = """
        UPDATE dbo.ЗамещенияСотрудников SET От=@Start,До=@Until
        WHERE КодЗамещенияСотрудников=@Id AND КодДокумента=@Document AND КодСотрудникаЗамещаемого=@Employee
          AND КодСотрудникаЗамещающего=@Deputy AND Изменено=@Stamp AND От=@OldStart AND До=@OldUntil;
        """;

    /// <summary>Только ещё не начавшееся замещение. Действующее сокращается обычным UPDATE.</summary>
    internal const string VacationReplacementDelete = """
        DELETE dbo.ЗамещенияСотрудников
        WHERE КодЗамещенияСотрудников=@Id AND КодДокумента=@Document AND КодСотрудникаЗамещаемого=@Employee
          AND КодСотрудникаЗамещающего=@Deputy AND Изменено=@Stamp AND От=@OldStart AND До=@OldUntil
          AND От>CONVERT(date,GETUTCDATE());
        """;

    #endregion

    #region ElectronicFormRemoval

    /// <summary>Удаление только ЭФ при подтверждённом сохранении карточки. Без изображений этот путь закрыт.</summary>
    internal const string DeleteElectronicForm = """
        IF NOT EXISTS (SELECT 1 FROM dbo.vwИзображенияДокументов WITH(UPDLOCK,HOLDLOCK) WHERE КодДокумента=@Id)
          OR EXISTS (SELECT 1 FROM dbo.vwИзображенияДокументов WITH(UPDLOCK,HOLDLOCK)
                     WHERE КодДокумента=@Id AND КодПечатнойФормы IS NOT NULL)
          OR EXISTS (SELECT 1 FROM dbo.vwСвязиДокументов WITH(HOLDLOCK)
                     WHERE КодДокументаОснования=@Id OR КодДокументаВытекающего=@Id)
          OR EXISTS (SELECT 1 FROM dbo.ПодписиДокументов WITH(HOLDLOCK)
                     WHERE КодДокумента=@Id AND КодИзображенияДокумента IS NULL)
        BEGIN RAISERROR(N'Состав документа не позволяет удалить электронную форму.',16,1); RETURN; END;
        DELETE dbo.vwДокументыДанные WHERE КодДокумента=@Id AND Изменено=@Stamp AND EXISTS(
            SELECT 1 FROM dbo.vwДокументы WHERE КодДокумента=@Id AND КодТипаДокумента=@Type);
        """;

    #endregion
}
