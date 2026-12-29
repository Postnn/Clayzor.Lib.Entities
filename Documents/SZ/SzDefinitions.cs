namespace Clayzor.Lib.Entities.Documents.SZ;

/// <summary>Пять независимых карт одного реестра. Данные сверены с ПоляДокументов.</summary>
public static class SzDefinitions
{
    /// <summary>Регистрация всех типов приложения.</summary>
    public static DocumentRegistry Register(SinglePayment? single=null,Generations? profile=null,ISzDirectory? access=null) => new DocumentRegistry()
        .Add(DomesticForm(access))
        .Add(CorrespondentForm())
        .Add(CurrencyTransferForm())
        .Add(TaxPaymentForm(single))
        .Add(ContributionsForm(profile));

    /// <summary>Рублёвая оплата через банк РФ.</summary>
    public static DocumentDefinition<Domestic> DomesticForm(ISzDirectory? access=null) =>
        new(new DocumentMap<Domestic>(2294,()=>new(),
            DocumentField<Domestic>.Bind(60,"КодЛица3",32,x=>x.Payer,(x,v)=>x with { Payer=v },true,-1,review:true),
            DocumentField<Domestic>.Bind(61,"КодЛица4",32,x=>x.Recipient,(x,v)=>x with { Recipient=v },true,-1,review:true),
            DocumentField<Domestic>.Bind(62,"КодСклада1",34,x=>x.Account,(x,v)=>x with { Account=v },true,-1,review:true),
            DocumentField<Domestic>.NonScalar(63,21,FieldPurpose.Basis,false),
            DocumentField<Domestic>.Bind(64,"Int1",10,x=>x.Vat,(x,v)=>x with { Vat=v },false,-1,review:true),
            DocumentField<Domestic>.Bind(67,"Дата2",5,x=>x.Due,(x,v)=>x with { Due=v },true,-1,review:true),
            DocumentField<Domestic>.Bind(68,"Money1",8,x=>x.Amount,(x,v)=>x with { Amount=v },false,2,review:true),
            DocumentField<Domestic>.Bind(69,"КодРесурса1",10,x=>x.Currency,(x,v)=>x with { Currency=v },true,-1,review:true),
            DocumentField<Domestic>.Bind(70,"Int2",10,x=>x.Mode,(x,v)=>x with { Mode=v },false,-1,review:true),
            DocumentField<Domestic>.Bind(71,"Money2",8,x=>x.Rate,(x,v)=>x with { Rate=v },false,-1,review:true),
            DocumentField<Domestic>.Bind(72,"Text300_1",1,x=>x.Purpose,(x,v)=>x with { Purpose=v },true,-1,review:true),
            DocumentField<Domestic>.NonScalar(74,21,FieldPurpose.Basis,true),
            DocumentField<Domestic>.NonScalar(676,21,FieldPurpose.Basis,false),
            DocumentField<Domestic>.Section<Allocation>(1440,64,"vat"),
            DocumentField<Domestic>.Section<Allocation>(1471,67,"budget"),
            DocumentField<Domestic>.Bind(1765,"КодЛица1",32,x=>x.PayerFor,(x,v)=>x with { PayerFor=v },false,-1,review:true),
            DocumentField<Domestic>.Bind(1766,"КодЛица2",32,x=>x.RecipientFor,(x,v)=>x with { RecipientFor=v },false,-1,review:true),
            DocumentField<Domestic>.Bind(1823,"КодЗаявки",40,x=>x.Request,(x,v)=>x with { Request=v },false,-1,review:false)))
        {
            Sections=["vat","budget"],
            BasisCheck=SQLQueries.SzCheckBasis,
            Bases=[new(63,[2300,2301,2303,2304,2305,2306,2307,2308,2309,2310,2311,2312,2313,2340,2341,2342,2039],false),
                   new(74,[2299,2320,2321,2324,2376,2070,2071,2077,2084,2098,2110,2078,2111,2115,2125,2145,2114,2150,2154,2156,2176,2243,2269,2271,2272,2283,2284],true),
                   new(676,[2378,2167,2164,2166],false)],
            Check=SzRules.Check,
            VerifyReferences=(db,tx,source,input,ct)=>SzStore.VerifyAsync(db,tx,source,input,ct,access),
            RestrictSign=(input,_)=>SzRules.Check(input).FirstOrDefault(x=>x.Blocks)?.Message
        };

    /// <summary>Рублёвая оплата через иностранный банк.</summary>
    public static DocumentDefinition<Correspondent> CorrespondentForm() =>
        new(new DocumentMap<Correspondent>(2327,()=>new(),
            DocumentField<Correspondent>.Bind(536,"Дата2",5,x=>x.Due,(x,v)=>x with { Due=v },true,-1,review:true),
            DocumentField<Correspondent>.Bind(537,"Money1",8,x=>x.Amount,(x,v)=>x with { Amount=v },true,2,review:true),
            DocumentField<Correspondent>.Bind(538,"КодРесурса1",10,x=>x.Currency,(x,v)=>x with { Currency=v },true,-1,review:true),
            DocumentField<Correspondent>.Bind(539,"Int2",10,x=>x.Mode,(x,v)=>x with { Mode=v },false,-1,review:true),
            DocumentField<Correspondent>.Bind(540,"Money2",8,x=>x.Rate,(x,v)=>x with { Rate=v },false,-1,review:true),
            DocumentField<Correspondent>.Bind(541,"КодЛица3",32,x=>x.Payer,(x,v)=>x with { Payer=v },true,-1,review:true),
            DocumentField<Correspondent>.Bind(542,"КодЛица4",32,x=>x.Recipient,(x,v)=>x with { Recipient=v },true,-1,review:true),
            DocumentField<Correspondent>.Bind(544,"КодСклада1",34,x=>x.Account,(x,v)=>x with { Account=v },true,-1,review:true),
            DocumentField<Correspondent>.Bind(546,"КодСклада2",34,x=>x.CorrespondentAccount,(x,v)=>x with { CorrespondentAccount=v },false,-1,review:true),
            DocumentField<Correspondent>.Bind(547,"Text300_1",1,x=>x.Purpose,(x,v)=>x with { Purpose=v },true,-1,review:true),
            DocumentField<Correspondent>.Bind(548,"Int1",10,x=>x.Vat,(x,v)=>x with { Vat=v },false,-1,review:true),
            DocumentField<Correspondent>.NonScalar(549,21,FieldPurpose.Basis,false),
            DocumentField<Correspondent>.NonScalar(550,21,FieldPurpose.Basis,true),
            DocumentField<Correspondent>.NonScalar(551,21,FieldPurpose.Basis,false),
            DocumentField<Correspondent>.Section<Allocation>(1441,64,"vat"),
            DocumentField<Correspondent>.Section<Allocation>(1473,67,"budget"),
            DocumentField<Correspondent>.Bind(1767,"КодЛица2",32,x=>x.RecipientFor,(x,v)=>x with { RecipientFor=v },false,-1,review:true),
            DocumentField<Correspondent>.Bind(1769,"КодЛица1",32,x=>x.PayerFor,(x,v)=>x with { PayerFor=v },false,-1,review:true),
            DocumentField<Correspondent>.Bind(1825,"КодЗаявки",40,x=>x.Request,(x,v)=>x with { Request=v },false,-1,review:false)))
        {
            Sections=["vat","budget"],
            BasisCheck=SQLQueries.SzCheckBasis,
            Bases=[new(549,[2300,2301,2303,2304,2305,2306,2307,2308,2309,2310,2311,2312,2313,2340,2341,2342,2039],false),
                   new(550,[2299,2320,2321,2324,2376,2070,2071,2077,2110,2078,2145,2114,2150,2156,2272,2283,2284],true),
                   new(551,[2166,2378],false)],
            Check=SzRules.Check,
            VerifyReferences=(db,tx,source,input,ct)=>SzStore.VerifyAsync(db,tx,source,input,ct),
            RestrictSign=(input,_)=>SzRules.Check(input).FirstOrDefault(x=>x.Blocks)?.Message
        };

    /// <summary>Валютная оплата.</summary>
    public static DocumentDefinition<CurrencyTransfer> CurrencyTransferForm() =>
        new(new DocumentMap<CurrencyTransfer>(2295,()=>new(),
            DocumentField<CurrencyTransfer>.Bind(173,"КодРесурса1",4,x=>x.Currency,(x,v)=>x with { Currency=v },true,-1,review:true),
            DocumentField<CurrencyTransfer>.Bind(174,"Дата2",5,x=>x.Due,(x,v)=>x with { Due=v },true,-1,review:true),
            DocumentField<CurrencyTransfer>.NonScalar(175,21,FieldPurpose.Basis,false),
            DocumentField<CurrencyTransfer>.NonScalar(176,21,FieldPurpose.Basis,true),
            DocumentField<CurrencyTransfer>.Bind(177,"КодСклада2",34,x=>x.CorrespondentAccount,(x,v)=>x with { CorrespondentAccount=v },false,-1,review:true),
            DocumentField<CurrencyTransfer>.Bind(178,"КодРесурса2",10,x=>x.PaymentCurrency,(x,v)=>x with { PaymentCurrency=v },true,-1,review:true),
            DocumentField<CurrencyTransfer>.Bind(179,"Text300_1",1,x=>x.Purpose,(x,v)=>x with { Purpose=v },true,-1,review:true),
            DocumentField<CurrencyTransfer>.Bind(180,"КодЛица3",32,x=>x.Payer,(x,v)=>x with { Payer=v },true,-1,review:true),
            DocumentField<CurrencyTransfer>.Bind(181,"КодЛица4",32,x=>x.Recipient,(x,v)=>x with { Recipient=v },true,-1,review:true),
            DocumentField<CurrencyTransfer>.Bind(182,"КодСклада1",34,x=>x.Account,(x,v)=>x with { Account=v },true,-1,review:true),
            DocumentField<CurrencyTransfer>.Bind(184,"Money1",8,x=>x.Amount,(x,v)=>x with { Amount=v },true,2,review:true),
            DocumentField<CurrencyTransfer>.NonScalar(185,21,FieldPurpose.Basis,false),
            DocumentField<CurrencyTransfer>.NonScalar(186,21,FieldPurpose.Basis,false),
            DocumentField<CurrencyTransfer>.Section<Allocation>(1472,67,"budget"),
            DocumentField<CurrencyTransfer>.Bind(1542,"Int6",10,x=>x.Commission,(x,v)=>x with { Commission=v },false,-1,review:true),
            DocumentField<CurrencyTransfer>.Bind(1768,"КодЛица2",32,x=>x.RecipientFor,(x,v)=>x with { RecipientFor=v },false,-1,review:true),
            DocumentField<CurrencyTransfer>.Bind(1770,"КодЛица1",32,x=>x.PayerFor,(x,v)=>x with { PayerFor=v },false,-1,review:true),
            DocumentField<CurrencyTransfer>.Bind(1824,"КодЗаявки",40,x=>x.Request,(x,v)=>x with { Request=v },false,-1,review:false)))
        {
            Sections=["budget"],
            BasisCheck=SQLQueries.SzCheckBasis,
            Bases=[new(175,[2300,2301,2303,2304,2305,2306,2307,2308,2309,2310,2311,2312,2313,2340,2341,2342,2372,2039],false),
                   new(176,[2299,2320,2321,2324,2376,2070,2077,2071,2111,2078,2110,2156,2150,2114,2145,2284,2280,2283],true),
                   new(185,[2343],false),
                   new(186,[2166,2378],false)],
            Check=SzRules.Check,
            VerifyReferences=(db,tx,source,input,ct)=>SzStore.VerifyAsync(db,tx,source,input,ct),
            RestrictSign=(input,_)=>SzRules.Check(input).FirstOrDefault(x=>x.Blocks)?.Message
        };

    /// <summary>Оплата налогов.</summary>
    public static DocumentDefinition<TaxPayment> TaxPaymentForm(SinglePayment? single=null) =>
        new(new DocumentMap<TaxPayment>(2328,()=>new(),
            DocumentField<TaxPayment>.Bind(552,"Дата2",5,x=>x.Due,(x,v)=>x with { Due=v },true,-1,review:true),
            DocumentField<TaxPayment>.Bind(553,"Money1",8,x=>x.Amount,(x,v)=>x with { Amount=v },true,2,review:true),
            DocumentField<TaxPayment>.Bind(554,"Int1",10,x=>x.TaxKind,(x,v)=>x with { TaxKind=v },false,-1,review:true),
            DocumentField<TaxPayment>.Bind(557,"КодЛица1",32,x=>x.Payer,(x,v)=>x with { Payer=v },true,-1,review:true),
            DocumentField<TaxPayment>.Bind(558,"КодЛица2",32,x=>x.Recipient,(x,v)=>x with { Recipient=v },true,-1,review:true),
            DocumentField<TaxPayment>.Bind(560,"КодСклада1",34,x=>x.Account,(x,v)=>x with { Account=v },true,-1,review:true),
            DocumentField<TaxPayment>.Bind(561,"Text50_1",1,x=>x.Kbk,(x,v)=>x with { Kbk=v },true,-1,review:true),
            DocumentField<TaxPayment>.Bind(562,"Text50_2",1,x=>x.Period,(x,v)=>x with { Period=v },false,-1,review:true),
            DocumentField<TaxPayment>.Bind(563,"Text300_1",1,x=>x.Purpose,(x,v)=>x with { Purpose=v },true,-1,review:true),
            DocumentField<TaxPayment>.Bind(649,"Text50_3",1,x=>x.Okato,(x,v)=>x with { Okato=v },false,-1,review:true),
            DocumentField<TaxPayment>.Bind(1478,"КодРесурса1",4,x=>x.Currency,(x,v)=>x with { Currency=v },true,-1,review:true),
            DocumentField<TaxPayment>.Bind(1519,"Int2",10,x=>x.Status,(x,v)=>x with { Status=v },true,-1,review:true),
            DocumentField<TaxPayment>.Bind(1797,"Text50_11",1,x=>x.Oktmo,(x,v)=>x with { Oktmo=v },false,-1,review:true)))
        {
            Sections=[],
            Bases=[],
            Check=input=>SzRules.Check(input,single),
            VerifyReferences=(db,tx,source,input,ct)=>SzStore.VerifyAsync(db,tx,source,input,ct),
            RestrictSign=(input,_)=>SzRules.Check(input,single).FirstOrDefault(x=>x.Blocks)?.Message
        };

    /// <summary>Страховые взносы.</summary>
    public static DocumentDefinition<Contributions> ContributionsForm(Generations? profile=null) =>
        new(new DocumentMap<Contributions>(2329,()=>new(),
            DocumentField<Contributions>.Bind(564,"Дата2",5,x=>x.Due,(x,v)=>x with { Due=v },true,-1,review:true),
            DocumentField<Contributions>.Bind(565,"Money1",8,x=>x.Amount,(x,v)=>x with { Amount=v },false,2,review:true),
            DocumentField<Contributions>.Bind(566,"КодЛица1",32,x=>x.Payer,(x,v)=>x with { Payer=v },true,-1,review:true),
            DocumentField<Contributions>.Bind(567,"КодЛица2",32,x=>x.Recipient,(x,v)=>x with { Recipient=v },true,-1,review:true),
            DocumentField<Contributions>.Bind(569,"КодСклада1",34,x=>x.Account,(x,v)=>x with { Account=v },true,-1,review:true),
            DocumentField<Contributions>.Bind(570,"Text300_1",1,x=>x.Purpose,(x,v)=>x with { Purpose=v },true,-1,review:true),
            DocumentField<Contributions>.Bind(571,"Text50_2",1,x=>x.Period,(x,v)=>x with { Period=v },true,-1,review:true),
            DocumentField<Contributions>.Bind(650,"Text50_3",1,x=>x.Okato,(x,v)=>x with { Okato=v },false,-1,review:true),
            DocumentField<Contributions>.Bind(651,"Text50_4",1,x=>x.Reg7,(x,v)=>x with { Reg7=v },false,-1,review:true),
            DocumentField<Contributions>.Bind(652,"Text50_5",1,x=>x.Reg6,(x,v)=>x with { Reg6=v },false,-1,review:true),
            DocumentField<Contributions>.Bind(653,"Text50_6",1,x=>x.Reg5,(x,v)=>x with { Reg5=v },false,-1,review:true),
            DocumentField<Contributions>.Bind(654,"Text50_7",1,x=>x.Reg4,(x,v)=>x with { Reg4=v },false,-1,review:true),
            DocumentField<Contributions>.Bind(655,"Text50_8",1,x=>x.Reg3,(x,v)=>x with { Reg3=v },false,-1,review:true),
            DocumentField<Contributions>.Bind(656,"Text50_9",1,x=>x.Reg2,(x,v)=>x with { Reg2=v },false,-1,review:true),
            DocumentField<Contributions>.Bind(657,"Text50_10",1,x=>x.Reg1,(x,v)=>x with { Reg1=v },false,-1,review:true),
            DocumentField<Contributions>.Bind(658,"Money2",8,x=>x.Sum1,(x,v)=>x with { Sum1=v },false,-1,review:true),
            DocumentField<Contributions>.Bind(659,"Money3",8,x=>x.Sum2,(x,v)=>x with { Sum2=v },false,-1,review:true),
            DocumentField<Contributions>.Bind(660,"Money4",8,x=>x.Sum3,(x,v)=>x with { Sum3=v },false,-1,review:true),
            DocumentField<Contributions>.Bind(661,"Money5",8,x=>x.Sum4,(x,v)=>x with { Sum4=v },false,-1,review:true),
            DocumentField<Contributions>.Bind(662,"Money6",8,x=>x.Sum5,(x,v)=>x with { Sum5=v },false,-1,review:true),
            DocumentField<Contributions>.Bind(663,"Money7",8,x=>x.Sum6,(x,v)=>x with { Sum6=v },false,-1,review:true),
            DocumentField<Contributions>.Bind(664,"Money8",8,x=>x.Sum7,(x,v)=>x with { Sum7=v },false,-1,review:true),
            DocumentField<Contributions>.Bind(1477,"КодРесурса1",4,x=>x.Currency,(x,v)=>x with { Currency=v },true,-1,review:true),
            DocumentField<Contributions>.Bind(1520,"Int2",10,x=>x.Status,(x,v)=>x with { Status=v },true,-1,review:true),
            DocumentField<Contributions>.Bind(1521,"Money9",8,x=>x.Distributed,(x,v)=>x with { Distributed=v },false,-1,review:true),
            DocumentField<Contributions>.Bind(1798,"Text50_11",1,x=>x.Oktmo,(x,v)=>x with { Oktmo=v },false,-1,review:true)))
        {
            Sections=[],
            Bases=[],
            Check=input=>SzRules.Check(input,null,profile),
            VerifyReferences=(db,tx,source,input,ct)=>SzStore.VerifyAsync(db,tx,source,input,ct),
            RestrictSign=(input,_)=>SzRules.Check(input,null,profile).FirstOrDefault(x=>x.Blocks)?.Message
        };
}
