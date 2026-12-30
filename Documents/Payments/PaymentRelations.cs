using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Documents.SZ;

namespace Clayzor.Lib.Entities.Documents.Payments;

/// <summary>Разрешённая метаданными команда вытекающей формы. Адрес не берётся из URL пользователя.</summary>
public sealed record PaymentRoute
{
    /// <summary>Тип дочернего документа.</summary>
    public int Kind {get;init;}
    /// <summary>Поле в дочернем документе.</summary>
    public int Field {get;init;}
    /// <summary>Кардинальность направления.</summary>
    public int Mode {get;init;}
    /// <summary>Название типа.</summary>
    public string Title {get;init;}="";
    /// <summary>Серверный адрес получателя.</summary>
    public string Address {get;init;}="";
    /// <summary>Запрет на изменение основания.</summary>
    public bool Blocked {get;init;}
    /// <summary>Разрешение входа по известной паре типа и поля.</summary>
    public bool Supported=>(Kind,Field) is (2071,1639) or (2078,1633) or (2145,1631) or (2176,1636);
}

/// <summary>Граф доступных документов по фактическому направлению связи.</summary>
public sealed class PaymentRelations(DocumentSources sources)
{
    /// <summary>Только маршруты данного владельца.</summary>
    public async Task<PaymentRoute[]> Routes(int type,int id,CancellationToken ct)
    {
        if(id<=0 || type is not (2066 or 2259 or 2339))throw new DocumentRuleException("Нет документа для перехода.");
        await sources.Actor.VerifyAsync(ct);
        return (await sources.Archive.QueryRequiredAsync<PaymentRoute>(SQLQueries.PaymentRelatedRoutes,new {type,id},ct))
            .Where(x=>x.Supported).ToArray();
    }

    /// <summary>Для занятого одиночного поля создание запрещено также при неполном чтении.</summary>
    public async Task<Choice[]> Children(int type,int id,PaymentRoute route,CancellationToken ct)
    {
        if(!route.Supported || id<=0)throw new DocumentRuleException("Проверьте поле основания.");
        await sources.Actor.CurrentAsync(ct);
        var rows=await sources.Archive.QueryRequiredAsync<Choice>(SQLQueries.PaymentRelatedRows,
            new {type,id,route.Kind,route.Field},ct);
        if(rows.Any(x=>x.Id<=0))throw new DocumentRuleException("Доступна только часть связанных документов.");
        return [..rows];
    }
}
