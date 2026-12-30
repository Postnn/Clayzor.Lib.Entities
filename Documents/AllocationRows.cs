using System.Data.Common;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Documents.SZ;
using Dapper;

namespace Clayzor.Lib.Entities.Documents;

/// <summary>Позиции платежей и СЗ с одинаковым порядком, версией и квитанцией строки.</summary>
internal sealed class AllocationRows(string key,bool payment):ISqlDocumentSection
{
    public string Key=>key;
    private string View=>payment ? (key=="vat"?"dbo.vwПозицииОплат":"dbo.vwПозицииОплатПоБюджету") :
        key=="vat"?"dbo.vwПозицииСлужебокНаОплату":"dbo.vwПозицииСлужебокПоБюджету";
    private string Query(string operation)=>SQLQueries.AllocationRows(key=="vat",operation,payment);
    private sealed record Stored(int Id,DateTime Stamp,int Item,decimal Amount,decimal? Tax);
    private Task<IEnumerable<Stored>> Load(DbConnection db,DbTransaction tx,int owner,CancellationToken ct) =>
        db.QueryWithSqlContextAsync<Stored>(new(Query("read"),new {owner},tx,cancellationToken:ct));

    public async Task<IDocumentSection> ReadAsync(DbConnection db,DbTransaction tx,int id,int actor,CancellationToken ct)
    {
        var rights=await DocumentDb.Permissions(db,tx,View,ct);
        if(!rights.CanBrowse || actor<=0) throw new DocumentRuleException("Нет доступа к составу документа.");
        if(id==0) return SzRules.Section(key,0,[],rights);
        var data=await Load(db,tx,id,ct);
        return SzRules.Section(key,id,data.Select(x=>new DocumentRow<Allocation>(Guid.NewGuid(),id,key,x.Id,
            x.Stamp.Ticks,new(x.Item,x.Amount,x.Tax))),rights);
    }

    public async Task<IReadOnlyList<RowReceipt>> WriteAsync(DbConnection db,DbTransaction tx,int id,int actor,
        IDocumentSection changes,CancellationToken ct)
    {
        if(tx.Connection!=db || id<=0 || changes is not DocumentSection<Allocation> set ||
            set.Key!=key || set.DocumentId!=0 && set.DocumentId!=id || set.Validate().Any(x=>x.Blocks))
            throw new DocumentConflictException();
        var grants=await DocumentDb.Permissions(db,tx,View,ct);
        var position=await db.ExecuteScalarWithSqlContextAsync<int>(new(Query("last"),
            new {Owner=id},tx,cancellationToken:ct));
        var written=new Dictionary<int,Guid>();
        var plan=set.Plan();
        var reordered=set.Reordered;
        foreach(var change in plan)
        {
            var before=change.Before;
            var after=change.After;
            if(actor<=0 || !(before==null ? grants.CanInsert : after==null ? grants.CanDelete : grants.CanUpdate))
                throw new DocumentRuleException("Нет права на изменение состава.");
            var sql=Query(before==null?"insert":after==null?"delete":"update");
            var args=new { Owner=id, Id=before?.Id, Stamp=before==null?(DateTime?)null:new DateTime(before.Version),
                Position=reordered?change.Index+1:before==null?checked(++position):null, Item=after?.Data.Item,Amount=after?.Data.Amount,Tax=after?.Data.Tax };
            var result=await db.ExecuteScalarWithSqlContextAsync<int>(new(sql,args,tx,cancellationToken:ct));
            if(result<=0 || before!=null && result!=1) throw new DocumentConflictException();
            if(after!=null) written.Add(before?.Id??result,after.LocalId);
        }
        var saved=(await Load(db,tx,id,ct)).ToDictionary(x=>x.Id);
        return written.Select(x=>new RowReceipt(key,x.Value,x.Key,saved[x.Key].Stamp.Ticks)).ToArray();
    }
}