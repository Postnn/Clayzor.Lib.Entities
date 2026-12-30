using Clayzor.Lib.Entities.Documents.SZ;

namespace Clayzor.Lib.Entities.Documents.Payments;

/// <summary>Явные карты хранения платёжных документов.</summary>
public static class PaymentDefinitions
{
    /// <summary>Реестр приложения с независимыми политиками трёх форм.</summary>
    public static DocumentRegistry Register() => new DocumentRegistry().Add(Order()).Add(Swift()).Add(Memorial());

    /// <summary>Платёжное поручение.</summary>
    public static DocumentDefinition<PaymentOrder> Order() =>
        new(new DocumentMap<PaymentOrder>(2066,()=>new(),
            DocumentField<PaymentOrder>.Bind(1,"КодЛица3",32,x=>x.Payer,(x,v)=>x with { Payer=v },true,-1,review:true),
            DocumentField<PaymentOrder>.Bind(2,"КодЛица4",32,x=>x.Recipient,(x,v)=>x with { Recipient=v },true,-1,review:true),
            DocumentField<PaymentOrder>.Bind(3,"КодСклада1",34,x=>x.PayerAccount,(x,v)=>x with { PayerAccount=v },false,-1,review:true),
            DocumentField<PaymentOrder>.Bind(4,"КодСклада2",34,x=>x.RecipientAccount,(x,v)=>x with { RecipientAccount=v },true,-1,review:true),
            DocumentField<PaymentOrder>.Bind(5,"КодРесурса1",4,x=>x.Currency,(x,v)=>x with { Currency=v },true,-1,review:true),
            DocumentField<PaymentOrder>.Bind(7,"Дата3",5,x=>x.Received,(x,v)=>x with { Received=v },true,-1,review:true),
            DocumentField<PaymentOrder>.Bind(8,"Text300_1",2,x=>x.PayerName,(x,v)=>x with { PayerName=v },true,-1,review:true),
            DocumentField<PaymentOrder>.Bind(9,"Text300_2",2,x=>x.RecipientName,(x,v)=>x with { RecipientName=v },true,-1,review:true),
            DocumentField<PaymentOrder>.Bind(10,"Text50_1",1,x=>x.PayerInn,(x,v)=>x with { PayerInn=v },false,-1,review:true),
            DocumentField<PaymentOrder>.Bind(11,"Text50_2",1,x=>x.PayerBic,(x,v)=>x with { PayerBic=v },false,-1,review:true),
            DocumentField<PaymentOrder>.Bind(12,"Text50_3",1,x=>x.PayerNumber,(x,v)=>x with { PayerNumber=v },false,-1,review:true),
            DocumentField<PaymentOrder>.Bind(13,"Text50_4",1,x=>x.PayerClearing,(x,v)=>x with { PayerClearing=v },false,-1,review:true),
            DocumentField<PaymentOrder>.Bind(14,"Text100_3",2,x=>x.PayerBankName,(x,v)=>x with { PayerBankName=v },false,-1,review:true),
            DocumentField<PaymentOrder>.Bind(15,"Text50_5",1,x=>x.RecipientInn,(x,v)=>x with { RecipientInn=v },false,-1,review:true),
            DocumentField<PaymentOrder>.Bind(16,"Text50_6",1,x=>x.RecipientBic,(x,v)=>x with { RecipientBic=v },true,-1,review:true),
            DocumentField<PaymentOrder>.Bind(17,"Text50_7",1,x=>x.RecipientNumber,(x,v)=>x with { RecipientNumber=v },true,-1,review:true),
            DocumentField<PaymentOrder>.Bind(18,"Text50_8",1,x=>x.RecipientClearing,(x,v)=>x with { RecipientClearing=v },true,-1,review:true),
            DocumentField<PaymentOrder>.Bind(19,"Text100_4",2,x=>x.RecipientBankName,(x,v)=>x with { RecipientBankName=v },true,-1,review:true),
            DocumentField<PaymentOrder>.Bind(22,"Text1000_1",2,x=>x.Purpose,(x,v)=>x with { Purpose=v },true,-1,review:true),
            DocumentField<PaymentOrder>.Bind(23,"Money1",8,x=>x.Amount,(x,v)=>x with { Amount=v },true,2,review:true),
            DocumentField<PaymentOrder>.Bind(24,"Text100_5",1,x=>x.PayerKpp,(x,v)=>x with { PayerKpp=v },false,-1,review:true),
            DocumentField<PaymentOrder>.Bind(25,"Text100_6",1,x=>x.RecipientKpp,(x,v)=>x with { RecipientKpp=v },false,-1,review:true),
            DocumentField<PaymentOrder>.Bind(26,"Text300_5",2,x=>x.PayerBranch,(x,v)=>x with { PayerBranch=v },false,-1,review:true),
            DocumentField<PaymentOrder>.Bind(27,"Text300_6",2,x=>x.RecipientBranch,(x,v)=>x with { RecipientBranch=v },false,-1,review:true),
            DocumentField<PaymentOrder>.NonScalar(50,21,FieldPurpose.Basis,true),
            DocumentField<PaymentOrder>.NonScalar(451,21,FieldPurpose.Basis,false),
            DocumentField<PaymentOrder>.NonScalar(452,21,FieldPurpose.Basis,false),
            DocumentField<PaymentOrder>.NonScalar(494,21,FieldPurpose.Basis,true),
            DocumentField<PaymentOrder>.Bind(578,"Дата2",5,x=>x.Paid,(x,v)=>x with { Paid=v },true,-1,review:true),
            DocumentField<PaymentOrder>.Bind(666,"Int4",4,x=>x.VatCode,(x,v)=>x with { VatCode=v },false,-1,review:true),
            DocumentField<PaymentOrder>.Bind(667,"Money2",8,x=>x.Tax,(x,v)=>x with { Tax=v },false,-1,review:true),
            DocumentField<PaymentOrder>.Bind(755,"Text300_7",1,x=>x.Kbk,(x,v)=>x with { Kbk=v },false,-1,review:true),
            DocumentField<PaymentOrder>.Bind(756,"Text300_3",1,x=>x.Okato,(x,v)=>x with { Okato=v },false,-1,review:true),
            DocumentField<PaymentOrder>.Bind(757,"Text300_4",1,x=>x.Period,(x,v)=>x with { Period=v },false,-1,review:true),
            DocumentField<PaymentOrder>.Bind(788,"КодЛица1",32,x=>x.PayerFor,(x,v)=>x with { PayerFor=v },false,-1,review:true),
            DocumentField<PaymentOrder>.Bind(1048,"Decimal1",8,x=>x.Rate,(x,v)=>x with { Rate=v },true,8,review:true),
            DocumentField<PaymentOrder>.Section<Allocation>(1437,65,"vat",usesDocumentKey:true),
            DocumentField<PaymentOrder>.Bind(1444,"КодЛица2",32,x=>x.RecipientFor,(x,v)=>x with { RecipientFor=v },false,-1,review:true),
            DocumentField<PaymentOrder>.Section<Allocation>(1467,66,"budget",usesDocumentKey:true),
            DocumentField<PaymentOrder>.NonScalar(1512,21,FieldPurpose.Basis,false),
            DocumentField<PaymentOrder>.NonScalar(1623,21,FieldPurpose.Basis,true),
            DocumentField<PaymentOrder>.NonScalar(1626,21,FieldPurpose.Basis,true),
            DocumentField<PaymentOrder>.NonScalar(1627,21,FieldPurpose.Basis,true),
            DocumentField<PaymentOrder>.Bind(1773,"КодЛица5",32,x=>x.PayerBank,(x,v)=>x with { PayerBank=v },false,-1,review:true),
            DocumentField<PaymentOrder>.Bind(1796,"Flag1",7,x=>x.WithoutAccount,(x,v)=>x with { WithoutAccount=v },false,-1,review:true)))
        {
            Sections=["vat","budget"],
            Bases=[
                new(50,[2294,2327,2328,2329],true),
                new(451,[2039,2081,2111,2124,2150,2156,2234,2266,2300,2301,2302,2303,2304,2305,2306,2307,2308,2309,2310,2311,2312,2313,2340,2341,2342,2344,2352,2355,2374],false),
                new(452,[2110,2324],false),
                new(494,[2283,2284,2372],true),
                new(1512,[2073],false),
                new(1623,[2078,2145,2176],true),
                new(1626,[2071],true),
                new(1627,[2070],true)],
            BasisCheck=SQLQueries.SzCheckBasis,
            Check=PaymentRules.Check,
            CheckChanges=PaymentRules.CheckChanges,
            VerifyContentOnSign=true,
            VerifyReferences=PaymentStore.VerifyAsync
        };

    /// <summary>Перевод SWIFT.</summary>
    public static DocumentDefinition<SwiftTransfer> Swift() =>
        new(new DocumentMap<SwiftTransfer>(2259,()=>new(),
            DocumentField<SwiftTransfer>.Bind(458,"КодЛица3",32,x=>x.Payer,(x,v)=>x with { Payer=v },true,-1,review:true),
            DocumentField<SwiftTransfer>.Bind(459,"КодЛица4",32,x=>x.Recipient,(x,v)=>x with { Recipient=v },true,-1,review:true),
            DocumentField<SwiftTransfer>.Bind(460,"КодСклада1",34,x=>x.PayerAccount,(x,v)=>x with { PayerAccount=v },false,-1,review:true),
            DocumentField<SwiftTransfer>.Bind(461,"КодСклада2",34,x=>x.RecipientAccount,(x,v)=>x with { RecipientAccount=v },false,-1,review:true),
            DocumentField<SwiftTransfer>.Bind(462,"Money1",8,x=>x.Amount,(x,v)=>x with { Amount=v },true,-1,review:true),
            DocumentField<SwiftTransfer>.NonScalar(463,21,FieldPurpose.Basis,false),
            DocumentField<SwiftTransfer>.NonScalar(490,21,FieldPurpose.Basis,false),
            DocumentField<SwiftTransfer>.Bind(491,"КодРесурса1",10,x=>x.Currency,(x,v)=>x with { Currency=v },true,-1,review:true),
            DocumentField<SwiftTransfer>.NonScalar(492,21,FieldPurpose.Basis,true),
            DocumentField<SwiftTransfer>.Bind(493,"Text1000_1",1,x=>x.Purpose,(x,v)=>x with { Purpose=v },true,-1,review:true),
            DocumentField<SwiftTransfer>.Bind(670,"Int3",4,x=>x.VatCode,(x,v)=>x with { VatCode=v },false,-1,review:true),
            DocumentField<SwiftTransfer>.Bind(671,"Money2",8,x=>x.Tax,(x,v)=>x with { Tax=v },false,-1,review:true),
            DocumentField<SwiftTransfer>.NonScalar(673,21,FieldPurpose.Basis,true),
            DocumentField<SwiftTransfer>.Bind(675,"Дата2",3,x=>x.Paid,(x,v)=>x with { Paid=v },false,-1,review:true),
            DocumentField<SwiftTransfer>.Bind(789,"КодЛица1",32,x=>x.PayerFor,(x,v)=>x with { PayerFor=v },false,-1,review:true),
            DocumentField<SwiftTransfer>.Bind(908,"Дата3",5,x=>x.Received,(x,v)=>x with { Received=v },false,-1,review:true),
            DocumentField<SwiftTransfer>.Bind(909,"Money3",8,x=>x.Credit,(x,v)=>x with { Credit=v },true,-1,review:true),
            DocumentField<SwiftTransfer>.Section<Allocation>(1438,65,"vat",usesDocumentKey:true),
            DocumentField<SwiftTransfer>.Bind(1443,"КодЛица2",32,x=>x.RecipientFor,(x,v)=>x with { RecipientFor=v },false,-1,review:true),
            DocumentField<SwiftTransfer>.Bind(1451,"Text300_1",1,x=>x.PayerName,(x,v)=>x with { PayerName=v },true,-1,review:true),
            DocumentField<SwiftTransfer>.Bind(1452,"Text300_2",1,x=>x.RecipientName,(x,v)=>x with { RecipientName=v },true,-1,review:true),
            DocumentField<SwiftTransfer>.Bind(1453,"Text50_1",1,x=>x.PayerNumber,(x,v)=>x with { PayerNumber=v },true,-1,review:true),
            DocumentField<SwiftTransfer>.Bind(1454,"Text50_2",1,x=>x.RecipientNumber,(x,v)=>x with { RecipientNumber=v },false,-1,review:true),
            DocumentField<SwiftTransfer>.Section<Allocation>(1468,66,"budget",usesDocumentKey:true),
            DocumentField<SwiftTransfer>.Bind(1480,"Int1",7,x=>x.LossBearer,(x,v)=>x with { LossBearer=v },false,-1,review:true),
            DocumentField<SwiftTransfer>.Bind(1482,"Decimal1",8,x=>x.Rate,(x,v)=>x with { Rate=v },false,-1,review:true),
            DocumentField<SwiftTransfer>.NonScalar(1513,21,FieldPurpose.Basis,false),
            DocumentField<SwiftTransfer>.NonScalar(1628,21,FieldPurpose.Basis,true),
            DocumentField<SwiftTransfer>.NonScalar(1629,21,FieldPurpose.Basis,true),
            DocumentField<SwiftTransfer>.NonScalar(1630,21,FieldPurpose.Basis,true),
            DocumentField<SwiftTransfer>.Bind(1775,"КодЛица5",32,x=>x.PayerBank,(x,v)=>x with { PayerBank=v },false,-1,review:true),
            DocumentField<SwiftTransfer>.Bind(1792,"Text50_3",1,x=>x.PayerInn,(x,v)=>x with { PayerInn=v },false,-1,review:true),
            DocumentField<SwiftTransfer>.Bind(1793,"Text50_5",1,x=>x.RecipientInn,(x,v)=>x with { RecipientInn=v },false,-1,review:true)))
        {
            Sections=["vat","budget"],
            Bases=[
                new(463,[2039,2091,2150,2156,2271,2300,2301,2302,2303,2304,2305,2306,2307,2308,2309,2310,2311,2312,2313,2340,2341,2342,2344,2352,2355,2372,2374],false),
                new(490,[2110,2324],false),
                new(492,[2295],true),
                new(673,[2283,2284],true),
                new(1513,[2073],false),
                new(1628,[2078,2145,2176],true),
                new(1629,[2071],true),
                new(1630,[2070],true)],
            BasisCheck=SQLQueries.SzCheckBasis,
            Check=PaymentRules.Check,
            CheckChanges=PaymentRules.CheckChanges,
            VerifyContentOnSign=true,
            VerifyReferences=PaymentStore.VerifyAsync
        };

    /// <summary>Мемориальный ордер.</summary>
    public static DocumentDefinition<MemorialOrder> Memorial() =>
        new(new DocumentMap<MemorialOrder>(2339,()=>new(),
            DocumentField<MemorialOrder>.Bind(774,"КодЛица3",32,x=>x.Payer,(x,v)=>x with { Payer=v },true,-1,review:true),
            DocumentField<MemorialOrder>.Bind(775,"КодЛица4",32,x=>x.Recipient,(x,v)=>x with { Recipient=v },true,-1,review:true),
            DocumentField<MemorialOrder>.Bind(776,"КодСклада1",34,x=>x.PayerAccount,(x,v)=>x with { PayerAccount=v },false,-1,review:true),
            DocumentField<MemorialOrder>.Bind(777,"Money1",8,x=>x.Amount,(x,v)=>x with { Amount=v },true,-1,review:true),
            DocumentField<MemorialOrder>.Bind(778,"Text1000_1",1,x=>x.Purpose,(x,v)=>x with { Purpose=v },true,-1,review:true),
            DocumentField<MemorialOrder>.Bind(782,"КодСклада2",34,x=>x.RecipientAccount,(x,v)=>x with { RecipientAccount=v },false,-1,review:true),
            DocumentField<MemorialOrder>.NonScalar(783,21,FieldPurpose.Basis,false),
            DocumentField<MemorialOrder>.Bind(784,"Int1",7,x=>x.VatCode,(x,v)=>x with { VatCode=v },false,-1,review:true),
            DocumentField<MemorialOrder>.Bind(785,"Money2",8,x=>x.Tax,(x,v)=>x with { Tax=v },false,-1,review:true),
            DocumentField<MemorialOrder>.NonScalar(786,21,FieldPurpose.Basis,false),
            DocumentField<MemorialOrder>.Bind(787,"КодРесурса1",10,x=>x.Currency,(x,v)=>x with { Currency=v },true,-1,review:true),
            DocumentField<MemorialOrder>.Bind(790,"КодЛица1",32,x=>x.PayerFor,(x,v)=>x with { PayerFor=v },false,-1,review:true),
            DocumentField<MemorialOrder>.Section<Allocation>(1439,65,"vat",usesDocumentKey:true),
            DocumentField<MemorialOrder>.Bind(1445,"КодЛица2",32,x=>x.RecipientFor,(x,v)=>x with { RecipientFor=v },false,-1,review:true),
            DocumentField<MemorialOrder>.Bind(1455,"Text300_1",1,x=>x.PayerName,(x,v)=>x with { PayerName=v },true,-1,review:true),
            DocumentField<MemorialOrder>.Bind(1456,"Text300_2",1,x=>x.RecipientName,(x,v)=>x with { RecipientName=v },true,-1,review:true),
            DocumentField<MemorialOrder>.Bind(1457,"Text50_1",1,x=>x.PayerNumber,(x,v)=>x with { PayerNumber=v },false,-1,review:true),
            DocumentField<MemorialOrder>.Bind(1458,"Text50_2",1,x=>x.RecipientNumber,(x,v)=>x with { RecipientNumber=v },false,-1,review:true),
            DocumentField<MemorialOrder>.NonScalar(1514,21,FieldPurpose.Basis,false),
            DocumentField<MemorialOrder>.Bind(1794,"Text50_3",1,x=>x.PayerInn,(x,v)=>x with { PayerInn=v },false,-1,review:true),
            DocumentField<MemorialOrder>.Bind(1795,"Text50_5",1,x=>x.RecipientInn,(x,v)=>x with { RecipientInn=v },false,-1,review:true),
            DocumentField<MemorialOrder>.Bind(1804,"Decimal1",8,x=>x.Rate,(x,v)=>x with { Rate=v },false,-1,review:true)))
        {
            Sections=["vat"],
            Bases=[
                new(783,[2039,2300,2301,2302,2303,2304,2305,2306,2307,2308,2309,2310,2311,2312,2313,2340,2341,2342,2344,2352,2355,2372,2374],false),
                new(786,[2110,2324],false),
                new(1514,[2073],false)],
            BasisCheck=SQLQueries.SzCheckBasis,
            Check=PaymentRules.Check,
            CheckChanges=PaymentRules.CheckChanges,
            VerifyContentOnSign=true,
            VerifyReferences=PaymentStore.VerifyAsync
        };
}
