using System.Data;
using System.Data.Common;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Dapper;

namespace Clayzor.Lib.Entities.Stores;

/// <summary>Разрешённая строка панели участия.</summary>
public sealed record StoreReport(int Id,string Name,bool Included)
{
    /// <summary>Материализация из набора Dapper.</summary>
    public StoreReport():this(0,"",false){}
}

/// <summary>Подтверждённое право и проверка ссылок внутри текущей транзакции. Без поставщика запись закрыта.</summary>
public interface IStoreWriteAccess
{
    /// <summary>Проверить сотрудника, право операции, область ресурса, банк, стороны, договор и подразделение. Вернуть корень типа.</summary>
    Task<int> ValidateCardAsync(DbTransaction transaction,Employee actor,StoreCard card,CancellationToken token);
    /// <summary>Проверить изменение именно этого отчёта и полноту доступного состава.</summary>
    Task RequireCompleteReportAsync(DbTransaction transaction,Employee actor,int report,CancellationToken token);
}

/// <summary>Нет подтверждения commit. Повторять команду нельзя.</summary>
public sealed class StoreCommitUnknownException(Exception inner) : Exception("Не подтверждён результат записи. Не повторяйте операцию.",inner);

/// <summary>Запись карточки и явной разницы доступных связей в одной транзакции DS_person.</summary>
public static class StoreWrite
{
    /// <summary>Панель не содержит скрытых связей.</summary>
    public static async Task<StoreReport[]> ReportsAsync(DbManager persons,StoreCard card,CancellationToken token)=>
        (await persons.QueryRequiredAsync<StoreReport>(SQLQueries.StoreReportList,card,token)).ToArray();

    internal static Task<T> Atomic<T>(DbManager db,Func<DbConnection,DbTransaction,Task<T>> work,CancellationToken token)=>
        db.RunDbAsync(async connection=>
        {
            if(connection.State!=ConnectionState.Open) await connection.OpenAsync(token);
            await using var tx=await connection.BeginTransactionAsync(IsolationLevel.Serializable,token);
            T result;
            try
            {
                result=await work(connection,tx);
                token.ThrowIfCancellationRequested();
            }
            catch
            {
                try { await tx.RollbackAsync(CancellationToken.None); }
                catch(Exception error){throw new StoreCommitUnknownException(error);}
                throw;
            }
            try { await tx.CommitAsync(CancellationToken.None); }
            catch(Exception error){throw new StoreCommitUnknownException(error);}
            return result;
        });

    private static DynamicParameters Arguments(StoreCard c)
    {
        var p=new DynamicParameters();
        void Code(string key,int? id)=>p.Add(key,id is >0?id:null,DbType.Int32);
        Code("КодСклада",c.Id);
        Code("КодХранителя",c.Keeper);
        Code("КодРаспорядителя",c.Manager);
        Code("КодПодразделенияРаспорядителя",c.Department);
        Code("КодРесурса",c.Resource);
        Code("КодМестаХранения",c.Storage);
        Code("КодТипаСклада",c.Type);
        if(StoreRules.Contract(c)) Code("КодДоговора",c.Agreement);
        p.Add("Склад",c.Name);
        p.Add("IBAN",c.Iban??"");
        p.Add("Филиал",c.Branch??"");
        p.Add("Примечание",c.Note??"");
        p.Add("От",c.Start,DbType.DateTime);
        p.Add("По",c.End,DbType.DateTime);
        p.Add("RETURN_VALUE",dbType:DbType.Int32,direction:ParameterDirection.ReturnValue);
        return p;
    }

    /// <summary>Нет панели — нет изменений участия. Проверяем каждую изменяемую связь по свежим правам.</summary>
    public static Task<StoreCard> SaveAsync(DbManager db,IStoreWriteAccess access,Employee actor,StoreCard original,
        StoreCard value,StoreReport[] visible,int[]? selected,CancellationToken token)
        => SaveCoreAsync(db,access ?? throw new ArgumentNullException(nameof(access)),null,actor,original,value,visible,selected,token);

    /// <summary>Карточка Stores. Право на запись определяет процедура в сеансе текущего сотрудника.</summary>
    public static Task<StoreCard> SaveCardAsync(DbManager db,Employee actor,StoreCard original,StoreCard value,
        int? resourceRoot,StoreReport[] visible,int[]? selected,CancellationToken token)
        => SaveCoreAsync(db,null,resourceRoot,actor,original,value,visible,selected,token);

    private static Task<StoreCard> SaveCoreAsync(DbManager db,IStoreWriteAccess? access,int? resourceRoot,Employee actor,
        StoreCard original,StoreCard value,StoreReport[] visible,int[]? selected,CancellationToken token)
    {
        if(actor.Id<=0 || original.Id!=value.Id || value.Id<0) throw new UnauthorizedAccessException();
        var before=visible.ToDictionary(x=>x.Id,x=>x.Included);
        var chosen=selected?.ToHashSet();
        if(chosen!=null && (chosen.Count!=selected!.Length || !chosen.IsSubsetOf(before.Keys)))
            throw new UnauthorizedAccessException();
        return Atomic(db,async (connection,tx)=>
        {
            CommandDefinition Cmd(string sql,object args)=>new(sql,args,tx,cancellationToken:token);
            var root=access==null ? resourceRoot : await access.ValidateCardAsync(tx,actor,value,token);
            var card=StoreRules.Prepare(value,root);
            // Исторические реквизиты нельзя получить от клиента. Снимок сверяется с БД до SP.
            if(original.Id>0 && original.Type==card.Type)
            {
                if(!StoreRules.Bank(card.Type)) card=card with{Branch=original.Branch};
                if(card.Type!=2 && !card.Unknown && !original.Unknown) card=card with{Iban=original.Iban};
                if(!StoreRules.Warehouse(card.Type))
                    card=card with{Storage=original.Storage,Department=original.Department};
            }
            var allowed=await connection.QuerySingleOrDefaultAsync<StoreOption>(Cmd(SQLQueries.StoreReferencesAllowed,card));
            if(root is not >0 || allowed?.Root!=root) throw new UnauthorizedAccessException("Недоступны связанные данные склада.");
            async Task<StoreCard?> Read(int id)=>(await connection.QuerySingleOrDefaultAsync<StoreCard>(
                Cmd(SQLQueries.StoreCardRead,new{Id=id})))?.Decode();
            if(original.Id!=0 && await Read(original.Id)!=original)
                throw new InvalidOperationException("Склад изменён или недоступен. Перечитайте карточку.");
            var delta=before.Keys.Where(id=>chosen!=null && chosen.Contains(id)!=before[id]).Order().ToArray();
            if(delta.Length>0)
            {
                var current=(await connection.QueryAsync<StoreReport>(Cmd(SQLQueries.StoreReportList,card))).ToDictionary(x=>x.Id);
                foreach(var id in delta)
                    if(!current.TryGetValue(id,out var item) || item.Included!=before[id])
                        throw new InvalidOperationException("Изменились права или участие в отчётах.");
            }
            var args=Arguments(card);
            await connection.ExecuteAsync(new CommandDefinition(SQLQueries.StoreWrite,args,tx,
                commandType:CommandType.StoredProcedure,cancellationToken:token));
            var saved=args.Get<int?>("RETURN_VALUE");
            if(saved is not >0 || original.Id!=0 && saved!=original.Id)
                throw new InvalidOperationException("Не подтверждён код склада.");
            foreach(var report in delta)
            {
                var sql=chosen!.Contains(report)?SQLQueries.StoreReportAppend:SQLQueries.StoreReportRemove;
                if(await connection.ExecuteAsync(Cmd(sql,new{Report=report,Id=saved.Value}))!=1)
                    throw new InvalidOperationException("Не удалось изменить участие в отчёте.");
            }
            var result=await Read(saved.Value);
            var expected=card.Decode();
            if(result?.Id!=saved || result.Agreement.GetValueOrDefault()!=expected.Agreement.GetValueOrDefault() ||
                result.Start!=expected.Start || result.End!=expected.End || result.Type!=expected.Type ||
                result.Manager!=expected.Manager || result.Keeper!=expected.Keeper || result.Resource!=expected.Resource ||
                result.Storage.GetValueOrDefault()!=expected.Storage.GetValueOrDefault() ||
                result.Department.GetValueOrDefault()!=expected.Department.GetValueOrDefault() ||
                result.Unknown!=expected.Unknown || (result.Name??"")!=(expected.Name??"") ||
                (result.Iban??"")!=(expected.Iban??"") || (result.Branch??"")!=(expected.Branch??"") ||
                (result.Note??"")!=(expected.Note??""))
                throw new InvalidOperationException("Запись не подтверждена контрольным чтением.");
            return result;
        },token);
    }
}
