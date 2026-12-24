using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Entities.Stores;

/// <summary>Только видимые стороны документа. Отсутствие реквизитов не задаёт направление связи.</summary>
public sealed record StoreAgreement
{
    /// <summary>Первая сторона.</summary>
    public int? First {get;init;}
    /// <summary>Вторая сторона.</summary>
    public int? Second {get;init;}
    /// <summary>Есть ещё участники.</summary>
    public bool Other {get;init;}
    /// <summary>Участники без подтверждения ролей.</summary>
    public int[] Parties {get;init;}=[];

    /// <summary>Заполняет только пустые согласованные роли.</summary>
    public StoreCard Fill(StoreCard row)
    {
        if(Other || !StoreRules.Contract(row)) return row;
        if(First is >0 && Second is >0 && First!=Second)
        {
            if(row.Keeper>0 && row.Keeper!=First || row.Manager>0 && row.Manager!=Second) return row;
            return row with{Keeper=First,Manager=Second};
        }
        if(First!=null || Second!=null || Parties.Length!=2 || Parties.Any(i=>i<=0) || Parties[0]==Parties[1]) return row;
        if(row.Keeper is >0 && row.Manager==null && Parties.Contains(row.Keeper.Value))
            return row with{Manager=Parties.Single(x=>x!=row.Keeper)};
        if(row.Manager is >0 && row.Keeper==null && Parties.Contains(row.Manager.Value))
            return row with{Keeper=Parties.Single(x=>x!=row.Manager)};
        return row;
    }

    /// <summary>DS_doc. Запасной путь читает только список разрешённых кодов.</summary>
    public static async Task<StoreAgreement> ReadAsync(DbManager documents,int id,CancellationToken token)
    {
        var row=(await documents.QueryRequiredAsync<StoreAgreement>(SQLQueries.StoreAgreementRoles,new{Id=id},token)).SingleOrDefault();
        if(row!=null) return row;
        var parties=await documents.QueryRequiredAsync<int>(SQLQueries.StoreAgreementIds,new{Id=id},token);
        return new(){Parties=parties.ToArray()};
    }
}
