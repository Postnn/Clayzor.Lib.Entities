using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Clayzor.Lib.Entities.Documents.Payments.Bank;

/// <summary>Снимок стороны, включая данные для выгрузки на дату документа.</summary>
public sealed record BankParty(string Name,string Inn,string Account,string Bic,string Bank="",string Clearing="",string Kpp="");

/// <summary>Поручение, прошедшее отбор для выгрузки.</summary>
public sealed record BankOrder(int Id,string Number,DateOnly Date,decimal Amount,BankParty Payer,BankParty Recipient,
    string Purpose,string Kbk="",string Territory="",int? Status=null);

/// <summary>Одна принятая секция выписки без серверного идентификатора.</summary>
public sealed record StatementRow(int Line,string Number,DateOnly Date,decimal Amount,bool Incoming,
    BankParty Payer,BankParty Recipient,string Purpose,string Xml)
{
    /// <summary>Неизменённые дополнительные реквизиты секции до подтверждения импорта.</summary>
    public ImmutableDictionary<string,string> SourceFields {get;init;}=ImmutableDictionary<string,string>.Empty;
}

/// <summary>Результат структурной и построчной проверки до записи.</summary>
public sealed record Statement(string Account,IReadOnlyList<StatementRow> Rows,IReadOnlyList<string> Errors);

/// <summary>Формат обмена 1С 1.02. Кодировка файла не зависит от культуры браузера и ОС.</summary>
public static class BankCodec
{
    /// <summary>Локальный предел размера выписки, байт.</summary>
    public const int Limit=4*1024*1024;
    private static readonly Encoding Windows=CodePagesEncodingProvider.Instance.GetEncoding(1251,
        EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback)!;
    private static readonly CultureInfo Culture=CultureInfo.InvariantCulture;
    private const string Magic="1CClientBankExchange";
    private static string Clean(string value)=>value.Replace('\r',' ').Replace('\n',' ').Replace('\u00a0',' ').Replace("  "," ");
    private static string Date(DateOnly date)=>date.ToString("dd.MM.yyyy",Culture);

    /// <summary>Семь строк заголовка, 38 строк на документ, один конец файла. Без BOM.</summary>
    public static byte[] Export(DateOnly start,DateOnly end,IReadOnlyList<BankOrder> orders)
    {
        if(end<start || orders.Count is 0 or >1000 || orders.DistinctBy(x=>x.Id).Count()!=orders.Count)
            throw new DocumentRuleException("Проверьте период и выбранные документы.");
        var file=new StringBuilder();
        void Line(string key,string? value=null)
        {
            if(value?.Any(c=>c<' ' && c!='\r' && c!='\n')==true)
                throw new DocumentRuleException("В реквизитах есть управляющие символы.");
            file.Append(key);
            if(key is not (Magic or "КонецДокумента" or "КонецФайла"))file.Append('=').Append(Clean(value??""));
            file.Append("\r\n");
        }
        void Party(string key,BankParty party,bool payer)
        {
            if(string.IsNullOrWhiteSpace(party.Name) || string.IsNullOrWhiteSpace(party.Bank) ||
                string.IsNullOrWhiteSpace(party.Account) || string.IsNullOrWhiteSpace(party.Bic))
                throw new DocumentRuleException("Нет действующих реквизитов стороны или банка.");
            Line(key+"Счет",party.Account);
            Line(key,payer?(party.Inn+" "+party.Name).Trim():party.Name);
            Line(key+"ИНН",party.Inn);
            Line(key+"1",party.Name);
            Line(key+"РасчСчет",party.Account);
            Line(key+"Банк1",party.Bank);
            Line(key+"Банк2","");
            Line(key+"БИК",party.Bic);
            Line(key+"Корсчет",party.Clearing);
        }
        Line(Magic);
        Line("ВерсияФормата","1.02");
        Line("Кодировка","Windows");
        Line("Отправитель","Программа");
        Line("ДатаНачала",Date(start));
        Line("ДатаКонца",Date(end));
        Line("РасчСчет","");
        foreach(var x in orders)
        {
            if(x.Id<=0 || x.Date<start || x.Date>end || x.Amount<=0 || decimal.Round(x.Amount,2)!=x.Amount ||
                string.IsNullOrWhiteSpace(x.Purpose))throw new DocumentRuleException("Проверьте дату, сумму и назначение платежа.");
            Line("СекцияДокумент","Платежное поручение");
            Line("Номер",x.Number);
            Line("Дата",Date(x.Date));
            Line("Сумма",x.Amount.ToString("F2",Culture));
            Party("Плательщик",x.Payer,true);
            Party("Получатель",x.Recipient,false);
            Line("ВидПлатежа","");
            Line("ВидОплаты","01");
            Line("Код","0");
            Line("НазначениеПлатежа",x.Purpose);
            var kbk=string.Concat(x.Kbk.Where(c=>!char.IsWhiteSpace(c)));
            var zero=kbk.Length>0?"0":"";
            Line("СтатусСоставителя",kbk.Length>0?x.Status?.ToString("00",Culture)??"":"");
            Line("ПлательщикКПП",x.Payer.Kpp);
            Line("ПолучательКПП",x.Recipient.Kpp);
            Line("ПоказательКБК",kbk);
            Line("ОКАТО",kbk.Length>0?x.Territory:"");
            Line("ПоказательОснования",zero);
            Line("ПоказательПериода",zero);
            Line("ПоказательНомера",zero);
            Line("ПоказательДаты",zero);
            Line("ПоказательТипа","");
            Line("Очередность","5");
            Line("КонецДокумента");
        }
        Line("КонецФайла");
        try {return Windows.GetBytes(file.ToString());}
        catch(EncoderFallbackException){throw new DocumentRuleException("Текст не представим в Windows-1251.");}
    }

    /// <summary>Сначала проверяется структура всего файла. Ошибка одной секции не подменяет дату или сумму другой.</summary>
    public static Statement Parse(ReadOnlySpan<byte> bytes,string ownInn,int client)
    {
        if(bytes.Length is 0 or >Limit || client<=0 || string.IsNullOrWhiteSpace(ownInn))
            throw new DocumentRuleException("Проверьте размер файла, организацию и БК.");
        string file;
        try {file=Windows.GetString(bytes);}
        catch(DecoderFallbackException){throw new DocumentRuleException("Ожидается текст Windows-1251.");}
        if(file.Any(c=>c<' ' && c is not ('\r' or '\n' or '\t')))throw new DocumentRuleException("Файл содержит недопустимые символы.");
        using var reader=new StringReader(file);
        if(reader.ReadLine()!=Magic)throw new DocumentRuleException("Ожидается заголовок выписки 1С.");
        Dictionary<string,string> header=new(StringComparer.Ordinal);
        Dictionary<string,string>? section=null;
        List<(int Line,Dictionary<string,string> Values)> records=[];
        string? account=null;
        int line=1,begin=0;
        bool end=false,balance=false;
        DocumentRuleException Format()=>new($"Нарушена структура выписки в строке {line}.");
        while(reader.ReadLine() is {} raw)
        {
            line++;
            if(raw.Length>8192)throw Format();
            if(string.IsNullOrWhiteSpace(raw))continue;
            if(end)throw Format();
            if(raw=="КонецФайла")
            {
                if(section!=null)throw Format();
                end=true;
                continue;
            }
            if(raw=="СекцияРасчСчет" || raw.StartsWith("СекцияДокумент=",StringComparison.Ordinal))
            {
                if(section!=null || records.Count>=1000)throw Format();
                balance=raw=="СекцияРасчСчет";
                section=new(StringComparer.Ordinal);
                begin=line;
                if(!balance)
                {
                    var type=raw[(raw.IndexOf('=')+1)..].Trim();
                    if(type.Length==0)throw Format();
                    section.Add("СекцияДокумент",type);
                }
                continue;
            }
            if(raw is "КонецДокумента" or "КонецРасчСчет")
            {
                if(section==null || balance!=(raw=="КонецРасчСчет"))throw Format();
                if(!balance)records.Add((begin,section));
                section=null;
                continue;
            }
            var split=raw.IndexOf('=');
            if(split<1)throw Format();
            var key=raw[..split].Trim();
            var value=raw[(split+1)..].Trim();
            if(key.Length==0 || key.StartsWith("Секция",StringComparison.Ordinal) || key.StartsWith("Конец",StringComparison.Ordinal))
                throw Format();
            if(key=="РасчСчет")
            {
                if(section!=null && !balance || value=="" || value.Length>100 || account!=null && account!=value)
                    throw new DocumentRuleException("Требуется выписка по одному расчётному счёту.");
                account=value;
            }
            var fields=section??header;
            if(!fields.TryAdd(key,value) && fields[key]!=value)throw Format();
        }
        if(!end || account==null || records.Count==0 || header.GetValueOrDefault("ВерсияФормата","1.02")!="1.02" ||
           header.GetValueOrDefault("Кодировка","Windows")!="Windows")
            throw new DocumentRuleException("Проверьте конец файла, счёт, документы, версию 1.02 и кодировку Windows.");
        List<StatementRow> rows=[];
        List<string> errors=[];
        foreach(var (number,fields) in records)
        {
            try {rows.Add(Row(number,fields,account,ownInn,client,header.GetValueOrDefault("ДатаСоздания","")));}
            catch(DocumentRuleException e){errors.Add($"Строка {number}. {e.Message}");}
        }
        return new(account,rows,errors);
    }

    private static DateOnly? Day(string value)
    {
        if(value=="")return null;
        if(!DateOnly.TryParseExact(value,["dd.MM.yyyy","dd/MM/yyyy","yyyyMMdd"],Culture,DateTimeStyles.None,out var date) ||
            date.Year<1753)throw new DocumentRuleException("Проверьте дату.");
        return date;
    }

    private static StatementRow Row(int line,Dictionary<string,string> values,string account,string ownInn,int client,string created)
    {
        string Get(string key)=>values.GetValueOrDefault(key,"");
        string Token(string text,string length)
        {
            var tokens=Regex.Matches(text,@"(?<!\S)[0-9]{"+length+@"}(?=[\s,.?!]|$)");
            if(tokens.Count>1)throw new DocumentRuleException("Неоднозначные реквизиты в имени стороны.");
            return tokens.Count==1?tokens[0].Value:"";
        }
        BankParty Party(string key,bool payer)
        {
            var name=Get(key);
            if(name=="")name=Get(key+"1");
            var number=Get(key+"Счет");
            if(payer && Token(name,"20") is {Length:>0} token)
            {
                if(number!="" && number!=token)throw new DocumentRuleException("Счёт в имени отличается от явного счёта.");
                number=token;
            }
            var inn=Get(key+"ИНН");
            if(inn=="")inn=Token(name,"10,12");
            if(number==account)
            {
                if(inn=="")inn=ownInn;
                if(inn!=ownInn)throw new DocumentRuleException("ИНН владельца счёта не совпадает.");
            }
            if(name.Length is 0 or >300 || number.Length is 0 or >100 || inn.Length>50)
                throw new DocumentRuleException("Проверьте имя, ИНН и счёт стороны.");
            return new(name,inn,number,Get(key+"БИК"),Kpp:Get(key+"КПП"));
        }
        var payer=Party("Плательщик",true);
        var recipient=Party("Получатель",false);
        var incoming=payer.Account!=account;
        if(incoming && recipient.Account!=account)throw new DocumentRuleException("Нет стороны со счётом выписки.");
        var debit=Day(Get("ДатаСписано"));
        var credit=Day(Get("ДатаПоступило"));
        var date=Day(Get("Дата"))??(incoming?credit:debit)??throw new DocumentRuleException("Не указана дата документа.");
        var number=Get("Номер");
        if(number.Length is 0 or >50)throw new DocumentRuleException("Не указан номер или превышено 50 символов.");
        if(!decimal.TryParse(Get("Сумма").Replace(',','.'),NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,Culture,out var gross)
            || gross==0 || gross is < -922337203685477.5807m or >922337203685477.5807m || decimal.Round(gross,4)!=gross)
            throw new DocumentRuleException("Сумма должна быть ненулевой с точностью до четырёх знаков.");
        gross=Math.Abs(gross);
        static string Stamp(DateOnly? day)=>day?.ToString("yyyyMMdd",Culture)??"";
        var data=new XElement("ImportDocument",new XElement("BankClientId",client),new XElement("Type",Get("СекцияДокумент")),
            new XElement("Number",number),new XElement("Date",Stamp(date)),new XElement("DateCreate",Stamp(Day(created)??credit)),
            new XElement("DateSpisano",Stamp(debit)),new XElement("DatePostupilo",Stamp(credit)),new XElement("RS",account));
        foreach(var (label,key,party) in new[]{("Плательщик","Platelshchik",payer),("Получатель","Poluchatel",recipient)})
        {
            data.Add(new XElement(key+"INN",party.Inn),new XElement(key+"BIK",party.Bic),new XElement(key,Get(label)),
                new XElement(key+"1",Get(label+"1")),new XElement(key+"RS",party.Account));
        }
        data.Add(new XElement("Summa",gross.ToString("0.00##",Culture)),new XElement("SummaDec",gross),new XElement("NaznacheniePlatezha",Get("НазначениеПлатежа")));
        return new(line,number,date,gross,incoming,payer,recipient,Get("НазначениеПлатежа"),data.ToString(SaveOptions.DisableFormatting))
            {SourceFields=values.ToImmutableDictionary()};
    }

    /// <summary>Прочитать только скалярные реквизиты разрешённой записи старого обмена.</summary>
    public static IReadOnlyDictionary<string,string> ReadXml(string xml)
    {
        using var reader=XmlReader.Create(new StringReader(xml),new XmlReaderSettings
            {DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=Limit});
        var doc=XDocument.Load(reader);
        if(doc.Root?.Name!="ImportDocument" || doc.Root.Elements().Any(x=>x.HasElements))
            throw new DocumentRuleException("Неверный формат записи БК.");
        return doc.Root.Elements().ToDictionary(x=>x.Name.LocalName,x=>x.Value,StringComparer.Ordinal);
    }
}
