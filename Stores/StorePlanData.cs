using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Dapper;

namespace Clayzor.Lib.Entities.Stores;

/// <summary>Чтение и атомарная запись одного плана с контролем исходного порядка.</summary>
public static class StorePlanData
{
    /// <summary>Варианты для сотрудника на DS_person.</summary>
    public static async Task<StoreOption[]> ChoicesAsync(DbManager persons,CancellationToken token)=>
        (await persons.QueryRequiredAsync<StoreOption>(SQLQueries.StorePlanReports,null,token)).ToArray();

    /// <summary>Список полностью заменяет предыдущую модель.</summary>
    public static async Task<StorePlan> ReadAsync(DbManager persons,int report,int[] selected,CancellationToken token)
    {
        if(report<=0 || !(await ChoicesAsync(persons,token)).Any(x=>x.Id==report)) throw new UnauthorizedAccessException();
        return new(report,await persons.QueryRequiredAsync<StorePosition>(SQLQueries.StorePlanRows,new{Report=report},token),selected);
    }

    /// <summary>Независимая проверка полноты и явного исключения строк, по три-четыре параметра на команду.</summary>
    public static Task<StorePlan> SaveAsync(DbManager persons,IStoreWriteAccess access,Employee actor,StorePlan plan,CancellationToken token)
    {
        var report=plan.Report;
        var before=plan.Original.ToArray();
        var rows=plan.Rows.ToArray();
        var removed=plan.Removed.ToArray();
        var selected=plan.Selected.ToArray();
        var ids=before.Select(x=>x.Id).ToHashSet();
        if(actor.Id<=0 || report<=0 || ids.Count!=before.Length || ids.Any(x=>x<=0) ||
            !ids.SetEquals(rows.Select(x=>x.Id).Concat(removed)) || rows.Length+removed.Length!=before.Length)
            throw new FormatException("Неверный состав плана.");
        return StoreWrite.Atomic(persons,async (connection,tx)=>
        {
            await access.RequireCompleteReportAsync(tx,actor,report,token);
            CommandDefinition Cmd(string sql,object args)=>new(sql,args,tx,cancellationToken:token);
            var current=(await connection.QueryAsync<StorePosition>(Cmd(SQLQueries.StorePlanRows,new{Report=report}))).ToArray();
            if(!current.Select(x=>(x.Id,x.Position)).SequenceEqual(before.Select(x=>(x.Id,x.Position))))
                throw new InvalidOperationException("Состав или порядок изменён другим сотрудником.");
            foreach(var id in removed)
                if(await connection.ExecuteAsync(Cmd(SQLQueries.StoreReportRemove,new{Report=report,Id=id}))!=1)
                    throw new InvalidOperationException("Связь изменилась.");
            var old=current.ToDictionary(x=>x.Id);
            var updated=rows.Select((r,i)=>old[r.Id] with{Position=i+1}).ToArray();
            foreach(var row in updated)
            {
                var previous=old[row.Id].Position;
                if(previous==row.Position) continue;
                if(await connection.ExecuteAsync(Cmd(SQLQueries.StorePlanMove,new{Report=report,row.Id,row.Position,Previous=previous}))!=1)
                    throw new InvalidOperationException("Позиция не изменена.");
            }
            return new StorePlan(report,updated,selected);
        },token);
    }
}
