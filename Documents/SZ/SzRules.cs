using System.Globalization;
using System.Text.RegularExpressions;

namespace Clayzor.Lib.Entities.Documents.SZ;

/// <summary>Строка распределения. У бюджета отсутствует сумма налога.</summary>
public sealed record Allocation(int Item,decimal Amount,decimal? Tax=null);

/// <summary>Привязка взноса к сумме, номеру и части поручения.</summary>
public sealed record Contribution(int Number,decimal? Amount,string Registration,int Part)
{
    /// <summary>Назначение меняется с поколением периода.</summary>
    public string Caption => Part switch
    {
        0=>"П.ф. 6%",1=>"П.ф. страховая часть",2=>"П.ф. накопительная часть",3=>"ФСС",
        4=>"ТФОМС",5=>"ФФОМС",6=>"Налог на доходы",7=>"ОПС (вредные условия труда по спецоценке)",
        8=>"ОПС (основной и пониженный тариф)",9=>"ВНиМ",10=>"ОМС",11=>"ОПС (тяжёлые условия труда по спецоценке)",
        _=>"Архивная строка "+Number
    };
}

/// <summary>Подтверждённые параметры ЕНП загружаются только из конфигурации сервера.</summary>
public sealed record SinglePayment(int Year,int RecipientId,int RecipientRSId,string Kbk,string Purpose)
{
    /// <summary>Ожидаемый хранитель счёта ЕНП, если он задан в профиле.</summary>
    public int? RecipientBankId {get;init;}

    /// <summary>Загружает цельный набор из настроек. Ошибочные или отсутствующие реквизиты исключают применение.</summary>
    public static SinglePayment? From(string? year,string? recipient,string? account,string? kbk,string? purpose)=>
        int.TryParse(year,out var y) && int.TryParse(recipient,out var r) && int.TryParse(account,out var a) &&
        y>=2000 && y<=DateTime.Today.Year && r>0 && a>0 && Usable(kbk,purpose)
            ?new(y,r,a,kbk!,purpose!):null;
    private static bool Usable(string? kbk,string? purpose)=>
        !string.IsNullOrWhiteSpace(kbk) && kbk.Length<=50 && !string.IsNullOrWhiteSpace(purpose) &&
        purpose.Length<=210 && DocumentValues.Representable(kbk) && DocumentValues.Representable(purpose);
    internal bool Enabled=>Year>=2000 && Year<=DateTime.Today.Year && RecipientId>0 && RecipientRSId>0 && Usable(Kbk,Purpose);
    /// <summary>Отказ не меняет обычные обязательные поля.</summary>
    public bool Matches(TaxPayment x)=>Enabled && x.Recipient==RecipientId && x.Account==RecipientRSId &&
        x.Kbk==Kbk && x.Purpose==Purpose && x.Okato=="" && x.Oktmo=="";
}

/// <summary>Пороговые годы определяет профиль развёртывания. Сравнение по периоду взноса.</summary>
public sealed record Generations(int Date11,int Date12,int Date14,int Date17)
{
    /// <summary>Подтверждённое историческое разбиение.</summary>
    public static Generations Legacy { get; }=new(2011,2012,2014,2017);

    /// <summary>Неполный или неупорядоченный профиль не определяет состав поручений.</summary>
    public bool Valid => Date11>=1980 && Date11<Date12 && Date12<Date14 && Date14<Date17 && Date17<=2080;

    /// <summary>Номера пар в порядке вывода.</summary>
    public string Visible(int year)
    {
        if(!Valid)throw new DocumentRuleException("Проверьте границы периодов взносов.");
        return year<Date11?"2173564":year<Date12?"2356":year<Date14?"236":year<Date17?"26":"21764";
    }
}

/// <summary>Правила формы, общие для экранов, печати и проверки при записи.</summary>
public static class SzRules
{
    /// <summary>Договор проверяется с учётом фактических сторон и представляемых лиц.</summary>
    public static void RequireAgreement(Commercial body,DateOnly date,Choice agreement)
    {
        if(agreement.MissingBody)throw new DocumentRuleException("Электронная форма договора недоступна.");
        if(agreement.Manager!=(body.RecipientFor??body.Recipient) || agreement.Other!=(body.PayerFor??body.Payer))
            throw new DocumentRuleException("Стороны договора не совпадают с участниками платежа.");
        if(agreement.Starts.HasValue && date<DateOnly.FromDateTime(agreement.Starts.Value) ||
            agreement.Ends.HasValue && date>DateOnly.FromDateTime(agreement.Ends.Value))
            throw new DocumentRuleException("Договор не действует на дату платежа.");
    }

    /// <summary>Приложение 2324 может наследовать стороны договора. Чужие значения не заменяют его условия.</summary>
    public static void RequireAttachment(Commercial body,DateOnly date,int? contract,Choice item)
    {
        if(item.Kind!=2324 || item.AgreementId==null || item.AgreementId!=contract || item.MissingBody)
            throw new DocumentRuleException("Приложение не относится к выбранному договору или его форма недоступна.");
        if(item.Other>0 && item.Other!=(body.PayerFor??body.Payer) || item.Manager>0 && item.Manager!=(body.RecipientFor??body.Recipient) ||
            item.Starts is DateTime first && DateOnly.FromDateTime(first)>date ||
            item.Ends is DateTime last && DateOnly.FromDateTime(last)<date)
            throw new DocumentRuleException("Проверьте стороны и срок действия приложения.");
    }

    /// <summary>Маршрут мастера определяется счётом и территорией хранителя.</summary>
    public static int Route(int currency,int country) => (currency,country) switch
    {
        (<=0,_) or (_,<=0)=>throw new DocumentRuleException("Не подтверждены валюта и страна банка."),
        (183,188)=>2294, (183,_)=>2327, _=>2295
    };

    /// <summary>Вход от договора использует страну исполнителя.</summary>
    public static int AutoRoute(int currency,int country) => country<=0 || currency<0
        ? throw new DocumentRuleException("Не подтверждены данные договора.")
        : country!=188 ? 2327 : currency is 0 or 183 ? 2294 : 2295;

    /// <summary>Дата по коду относительно месяца услуги.</summary>
    public static DateOnly PaymentDay(DateOnly service,int code,Func<DateOnly,bool> businessDay)
    {
        var date=PaymentSchedule.Limit(service,code).AddDays(-1);
        for (int i=0;i<31;i++,date=date.AddDays(-1))
            if (businessDay(date)) return date;
        throw new DocumentRuleException("Не найден рабочий день.");
    }

    /// <summary>Курс источника применяется один раз. В фиксированном режиме нет надбавки.</summary>
    public static decimal Rubles(decimal amount,int currency,int mode,decimal? value,DateOnly date,Func<DateOnly,decimal?> rate)
    {
        if (currency==183) return amount;
        var factor=mode switch { 0=>rate(date),1=>rate(date.AddDays(-1)),2=>value,_=>null };
        if (factor is not >0) throw new DocumentRuleException("Не указан курс валюты.");
        var converted=decimal.Round(amount*factor.Value,2,MidpointRounding.AwayFromZero);
        return mode==2 ? converted : AddPercent(converted,value);
    }

    private static decimal AddPercent(decimal converted,decimal? percent)=>
        decimal.Round(converted*(1+(percent??0)/100),2,MidpointRounding.AwayFromZero);

    /// <summary>Показывает курс единицы до четырёх знаков, но для суммы использует конвертацию всей базы.</summary>
    public static async Task<(DateOnly Day,decimal Rate,decimal Total)> ConvertAsync(decimal amount,int currency,int mode,
        decimal? value,DateOnly date,ISzDirectory directory,CancellationToken ct)
    {
        if(currency==183)return (date,1,amount);
        if(mode==2)return (date,value??0,Rubles(amount,currency,mode,value,date,_=>null));
        if(mode is not (0 or 1) || amount<=0)throw new DocumentRuleException("Проверьте сумму и режим конвертации.");
        var day=mode==1?date.AddDays(-1):date;
        var filter=new SzFilter("rate",day,Currency:currency){Principal=amount};
        var facts=await directory.Find(filter,"",currency,ct);
        if(facts is not [{Id:var key,Amount:decimal gross,Fraction:decimal factor}] || key!=currency || gross<=0 || factor<=0)
            throw new DocumentRuleException("Курс или сумма на выбранную дату не подтверждены.");
        return (day,factor,AddPercent(gross,value));
    }

    /// <summary>Включённый НДС. Отсутствие налога отлично от нулевой ставки.</summary>
    public static decimal? Included(decimal gross,decimal? fraction) => fraction switch
    {
        null=>null, <0=>throw new DocumentRuleException("Проверьте ставку НДС."),
        _=>decimal.Round(gross*fraction.Value/(1+fraction.Value),2,MidpointRounding.AwayFromZero)
    };

    /// <summary>Создаёт набор со своей проверкой и независимыми ключами строк.</summary>
    public static DocumentSection<Allocation> Section(string key,int owner,IEnumerable<DocumentRow<Allocation>> rows,TablePermissions? grants=null)
    {
        if (key is not ("vat" or "budget")) throw new DocumentRuleException("Неизвестный состав.");
        return new(key,owner,SectionState.Complete,rows,ordered:true,inputColumns:["Item","Amount"],
            checkChange:x=>grants==null || (x.Before==null?grants.CanInsert:x.After==null?grants.CanDelete:grants.CanUpdate)
                ? null:"Нет права на изменение этой позиции.",
            validate:x=>x.Item<=0 || x.Amount<=0 || decimal.Round(x.Amount,2)!=x.Amount ||
                key=="budget" && x.Tax!=null || x.Tax<0 || x.Tax>x.Amount ? "Проверьте реквизиты строки." : null,
            review:new(key=="vat"?"НДС":"Бюджет",x=>$"{x.Item} — {x.Amount:N2}")){SparseOrder=true};
    }

    /// <summary>Фиксированные варианты из справочника полей. Дополнения 19 и 31 принадлежат только форме налогов.</summary>
    public static IEnumerable<Choice> Options(string key)
    {
        static Choice Option(int id,string caption)=>new() {Id=id,Title=$"{id:00} — {caption}"};
        if(key=="tax-kind")
            return [Option(1,"НДС"),Option(2,"Налог на доходы"),Option(3,"Акциз"),Option(4,"Аванс на прибыль"),
                Option(5,"Прибыль"),Option(6,"Имущество"),Option(7,"ФСС"),Option(8,"ФСС от несчастных случаев"),Option(100,"Другой")];
        if(key is not ("tax-status" or "fund-status"))throw new DocumentRuleException("Не задан список статусов.");
        var list=new List<Choice> {Option(1,"Юридическое лицо"),Option(2,"Налоговый агент"),
            Option(6,"Участник внешнеэкономической деятельности"),Option(8,"Плательщик иных платежей в бюджет"),
            Option(9,"Индивидуальный предприниматель"),Option(13,"Физическое лицо"),
            Option(14,"Налогоплательщики, производящие выплаты физическим лицам")};
        if(key=="tax-status")
        {
            list.Add(Option(19,"Погашение задолженности удержанием из зарплаты должника"));
            list.Add(Option(31,"Исполнительное производство с УИН"));
        }
        return list;
    }

    /// <summary>Проверяет границы без исправления ошибочного периода на ближайший.</summary>
    public static string Period(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var m=Regex.Match(text.Trim().ToUpperInvariant(),@"^(ГД|КВ|МС|ДК|YEAR|QUARTER|MONTH|DECADE)\.([0-9]{2})\.([0-9]{2}|[0-9]{4})$");
        if (!m.Success) throw new DocumentRuleException("Укажите период в формате МС.01.2026.");
        var tag=m.Groups[1].Value switch { "YEAR"=>"ГД","QUARTER"=>"КВ","MONTH"=>"МС","DECADE"=>"ДК",var s=>s };
        int n=int.Parse(m.Groups[2].Value,CultureInfo.InvariantCulture), year=int.Parse(m.Groups[3].Value,CultureInfo.InvariantCulture);
        if (m.Groups[3].Length==2) year+=year<80?2000:1900;
        var limit=tag switch { "ГД"=>0,"КВ"=>4,"МС"=>12,_=>36 };
        if (year is <1980 or >2080 || n>limit || n==0 && limit>0)
            throw new DocumentRuleException("Период вне допустимого диапазона.");
        return $"{tag}.{n:00}.{year}";
    }

    /// <summary>Явное изменение одной пары без перезаписи остальных.</summary>
    public static Contributions Change(Contributions x,int n,decimal? amount,string registration) => n switch
    {
        1=>x with { Sum1=amount,Reg1=registration },
        2=>x with { Sum2=amount,Reg2=registration },
        3=>x with { Sum3=amount,Reg3=registration },
        4=>x with { Sum4=amount,Reg4=registration },
        5=>x with { Sum5=amount,Reg5=registration },
        6=>x with { Sum6=amount,Reg6=registration },
        7=>x with { Sum7=amount,Reg7=registration },
        _=>throw new ArgumentOutOfRangeException(nameof(n))
    };

    /// <summary>Порядок вывода, включая скрытые архивные пары по запросу.</summary>
    public static IEnumerable<Contribution> Lines(Contributions x,bool all=false,Generations? profile=null)
    {
        profile??=Generations.Legacy;
        var unknown=!profile.Valid;
        string period;
        try { period=Period(x.Period); }
        catch(DocumentRuleException) { period=""; unknown=true; }
        int year=period==""?profile.Date17:int.Parse(period[^4..],CultureInfo.InvariantCulture);
        var active=unknown?"2173564":profile.Visible(year);
        foreach (var n in new[]{2,1,7,3,5,6,4})
        {
            if (!all && !active.Contains((char)('0'+n))) continue;
            var part=unknown?-1:year<profile.Date17?n-1:n switch {1=>7,2=>8,4=>9,6=>10,7=>11,_=>-1};
            yield return n switch
            {
                1=>new(n,x.Sum1,x.Reg1,part),
                2=>new(n,x.Sum2,x.Reg2,part),
                3=>new(n,x.Sum3,x.Reg3,part),
                4=>new(n,x.Sum4,x.Reg4,part),
                5=>new(n,x.Sum5,x.Reg5,part),
                6=>new(n,x.Sum6,x.Reg6,part),
                7=>new(n,x.Sum7,x.Reg7,part),
                _=>throw new InvalidOperationException()
            };
        }
    }

    /// <summary>Суммы, которые при чтении нельзя ни скрыть, ни прибавить к текущему итогу.</summary>
    public static IEnumerable<Contribution> Hidden(Contributions fund,Generations profile)=>
        Lines(fund,true,profile).Except(Lines(fund,profile:profile)).Where(x=>x.Amount!=null);

    /// <summary>При смене поколения одинаковый номер поля может относиться к другому платежу.</summary>
    public static Contribution[] Incompatible(Contributions before,Contributions after,Generations profile)
    {
        var next=Lines(after,profile:profile).ToArray();
        return [..Lines(before,profile:profile).Where(x=>(x.Amount!=null || x.Registration!="") &&
            !next.Any(y=>y.Number==x.Number && y.Part==x.Part)).Concat(Hidden(before,profile))];
    }

    private static bool ValidMoney(decimal value)=>value>0 && decimal.Round(value,2)==value;

    /// <summary>Разрешённые части для сохранённого платежа. Пустой период имеет только начальную раскладку.</summary>
    public static IEnumerable<Contribution> Payable(Contributions fund,Generations profile)
    {
        if(!profile.Valid || string.IsNullOrWhiteSpace(fund.Period))return [];
        var lines=Lines(fund,profile:profile).ToArray();
        if(fund.Amount is not >0 || lines.Any(x=>x.Part<0 || x.Amount is decimal gross &&
                (!ValidMoney(gross) || string.IsNullOrWhiteSpace(x.Registration))) ||
            lines.Sum(x=>x.Amount)!=fund.Amount || Hidden(fund,profile).Any())return [];
        return lines.Where(x=>x.Amount>0);
    }

    /// <summary>Исторические территориальные коды определяются датой документа.</summary>
    public static (bool Okato,bool Oktmo) Territories(Fiscal tax,DateOnly date,DateOnly today)
    {
        var year=date==default?today.Year:date.Year;
        return (year<=2014 || tax.Okato!="",year>=2014 || tax.Oktmo!="");
    }

    /// <summary>Признаки архивного платежа с отдельной защищённой группой реквизитов.</summary>
    public static bool StoredSingle(TaxPayment payment,SinglePayment? single)=>
        single is {Enabled:true} && single.RecipientId==payment.Recipient && payment is
        {TaxKind:100,Recipient:>0,Account:>0,Okato:"",Oktmo:""} &&
        !string.IsNullOrWhiteSpace(payment.Kbk) && !string.IsNullOrWhiteSpace(payment.Purpose);

    internal static IEnumerable<DocumentIssue> TaxChanges(DocumentSnapshot<TaxPayment> source,
        DocumentContent<TaxPayment> input,SinglePayment? single)
    {
        if(source.Id==0)yield break; // У новой ЭФ применяется обычная проверка ниже.
        var old=source.Content.Body;
        var tax=input.Body;
        if(source.HasForm && StoredSingle(old,single))
        {
            if(tax.TaxKind!=old.TaxKind || old.Account!=tax.Account || old.Recipient!=tax.Recipient || old.Kbk!=tax.Kbk ||
                old.Purpose!=tax.Purpose || old.Okato!=tax.Okato || old.Oktmo!=tax.Oktmo)
                yield return new("TaxKind","Реквизиты сохранённого платежа нельзя заменить через изменение других полей.");
        }
        else if(InvalidSingle(tax,single))
            yield return new("TaxKind","Реквизиты ЕНП не подтверждены. Проверьте конфигурацию и получателя.");
    }

    private static bool InvalidSingle(TaxPayment stp,SinglePayment? single)=>stp.TaxKind==100 &&
        stp.Okato=="" && stp.Oktmo=="" && single?.Matches(stp)!=true;

    /// <summary>Пересчёт итогов и отказ при недостоверном вводе.</summary>
    public static IEnumerable<DocumentIssue> Check<T>(DocumentContent<T> input) where T:Memo => Check(input,null);

    /// <summary>Повторная сверка при сохранении и подписи.</summary>
    public static IEnumerable<DocumentIssue> Check<T>(DocumentContent<T> input,SinglePayment? single,Generations? profile=null) where T:Memo
    {
        var m=input.Body;
        if (m.Payer is not >0 || m.Recipient is not >0 || m.Account is not >0 || m.Currency is not >0)
            yield return new("Account","Выберите стороны, счёт и валюту.");
        if (m is not Contributions && (m.Amount is not >0 || decimal.Round(m.Amount.Value,2)!=m.Amount))
            yield return new("Amount","Введите положительную сумму с точностью до копеек.");
        if (m.Due==null || m.Due<input.Header.Date) yield return new("Due","Дата платежа раньше документа или отсутствует.");
        if (string.IsNullOrWhiteSpace(m.Purpose) || m.Purpose.Length>210)
            yield return new("Purpose","Назначение платежа должно содержать от 1 до 210 символов.");
        if (m is Commercial {Request:<=0} && input.Links.DocumentId==0) yield return new("Request","Укажите целый положительный номер заявки.");
        if (m is CurrencyTransfer fx)
        {
            if (fx.PaymentCurrency is null or <=0 or 183) yield return new("PaymentCurrency","Выберите иностранную валюту платежа.");
            if (Regex.IsMatch(m.Purpose,"[А-Яа-яЁё]")) yield return new("Purpose","Назначение содержит кириллицу.",false,false);
        }
        if (m is Correspondent { CorrespondentAccount:not >0 }) yield return new("CorrespondentAccount","Выберите счёт банка.");
        if (m is Domestic or Correspondent && m.Currency!=183)
        {
            var (mode,rate)=m is Domestic d?(d.Mode,d.Rate):(((Correspondent)(Memo)m).Mode,((Correspondent)(Memo)m).Rate);
            if (mode is not (0 or 1 or 2) || mode==2 && rate is not >0) yield return new("Mode","Проверьте режим и курс.");
        }
        foreach (var section in input.Sections.Items)
        {
            var rows=input.Sections.Get<Allocation>(section.Key).Rows;
            if (!rows.IsEmpty && rows.Sum(x=>x.Data.Amount)!=m.Amount)
                yield return new(section.Key,$"Расхождение с суммой документа {rows.Sum(x=>x.Data.Amount)-m.Amount:+0.00;-0.00}.");
        }
        if (m is not Fiscal tax) yield break;
        if (tax.Currency!=183 || !Options(tax is Contributions?"fund-status":"tax-status").Any(x=>x.Id==tax.Status)) yield return new("Status","Укажите статус плательщика и рубли.");
        if (tax is TaxPayment payment)
        {
            if(!Options("tax-kind").Any(x=>x.Id==payment.TaxKind))yield return new("TaxKind","Укажите вид налога.");
            if(string.IsNullOrWhiteSpace(payment.Kbk))yield return new("Kbk","Укажите КБК.");
        }
        if (tax is TaxPayment stp && input.Links.DocumentId==0 && InvalidSingle(stp,single))
            yield return new("TaxKind","Реквизиты ЕНП не подтверждены. Проверьте конфигурацию и получателя.");
        if (tax.Oktmo!="" && !Regex.IsMatch(tax.Oktmo,@"\A[0-9]{8}([0-9]{3})?\z"))
            yield return new("Oktmo","ОКТМО должен содержать 8 или 11 цифр.");
        if (tax.Oktmo=="" && tax.Okato=="" && tax is not TaxPayment {TaxKind:100})
            yield return new(input.Header.Date.Year<2014?"Okato":"Oktmo","Укажите ОКАТО или ОКТМО.");
        bool valid;
        try { valid=Period(tax.Period)==tax.Period; } catch(DocumentRuleException) { valid=false; }
        if (!valid || tax is Contributions && tax.Period=="")
        {
            yield return new("Period","Проверьте налоговый период.");
            yield break;
        }
        if (tax is not Contributions c) yield break;
        if(profile is {Valid:false})yield return new("Period","Некорректны границы периодов взносов.");
        var lines=Lines(c,false,profile).ToArray();
        if (Hidden(c,profile??Generations.Legacy).Any()) yield return new("Period","Остались суммы другого периода.");
        foreach (var x in lines.Where(x=>x.Amount!=null))
        {
            if (!ValidMoney(x.Amount!.Value))
                yield return new($"Sum{x.Number}",$"Проверьте сумму взноса «{x.Caption}».");
            if(string.IsNullOrWhiteSpace(x.Registration))
                yield return new($"Reg{x.Number}",$"Укажите регистрационный номер для «{x.Caption}».");
        }
        if (c.Amount is not >0 || lines.Sum(x=>x.Amount)!=c.Amount)
            yield return new($"Sum{lines[0].Number}","Проверьте суммы взносов и общий итог.");
    }
}
