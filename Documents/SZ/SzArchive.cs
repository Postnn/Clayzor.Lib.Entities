using System.Data.Common;
using Clayzor.Lib.DALC;
using Microsoft.Data.SqlClient;

namespace Clayzor.Lib.Entities.Documents.SZ;

/// <summary>Только для явно подтверждённого профиля архива. Разрешено доказать отсутствие последствий.</summary>
internal sealed class SzArchive : ISqlFinancialVisibility,ISqlRemovalProof
{
    private static bool Valid(int type,int id,int actor) =>
        type is 2294 or 2327 or 2295 or 2328 or 2329 && id>0 && actor>0;

    // Пустой vwТранзакции не доказывает отсутствия проводок. Их удаление здесь не реализуется.
    /// <inheritdoc/>
    public async Task<bool> IsCompleteAsync(DbConnection db,DbTransaction? tx,int type,int id,int actor,CancellationToken ct)
    {
        if(!Valid(type,id,actor))return false;
        const string table="dbo.Транзакции";
        var access=await db.QuerySingleWithSqlContextAsync<TablePermissions>(new(SQLQueries.TableAccess,
            new {TableName=table,BrowseSource=table},tx,cancellationToken:ct));
        return access.CanSelect && await db.QuerySingleWithSqlContextAsync<int>(new(SQLQueries.SzNoTransactions,
            new {Type=type,Id=id,Actor=actor},tx,cancellationToken:ct))==1;
    }

    /// <inheritdoc/>
    public async Task<bool> CanRemoveAsync(DbConnection db,DbTransaction tx,int type,int id,int actor,
        DateTime? stamp,int[] images,CancellationToken ct)
    {
        if(!Valid(type,id,actor) || images.Length is 0 or >1000 || images.Any(x=>x<=0) ||
            images.Distinct().Count()!=images.Length)return false;
        try
        {
            if(!await IsCompleteAsync(db,tx,type,id,actor,ct))return false;
            if(await db.QuerySingleWithSqlContextAsync<int>(new(SQLQueries.SzArchiveAccess,
                transaction:tx,cancellationToken:ct))!=1)return false;
            return await db.QuerySingleWithSqlContextAsync<int>(new(SQLQueries.SzArchiveSafe,
                new {Id=id,Type=type,Stamp=stamp,Images=images,Count=images.Length},tx,cancellationToken:ct))==1;
        }
        catch(SqlException ex) when(stamp!=null && !ct.IsCancellationRequested && ex.Number is 207 or 208 or 229)
        {
            // Отсутствие объекта или доступа закрывает удаление. Ошибку после DELETE не перехватываем.
            return false;
        }
    }
}
