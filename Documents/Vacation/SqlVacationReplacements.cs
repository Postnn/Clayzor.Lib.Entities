using System.Collections.Immutable;
using System.Data;
using Clayzor.Lib.DALC;
using Dapper;

namespace Clayzor.Lib.Entities.Documents.Vacation;

/// <summary>Отдельные одноcтрочные транзакции DS_user. Условия F04 не изменяются.</summary>
public sealed class SqlVacationReplacements(DocumentSources sources,IDocumentStore<VacationBody> archive) : IVacationReplacements
{
    private const string Table="dbo.ЗамещенияСотрудников";

    private sealed class Permission
    {
        public bool CanChange { get; set; }
        public DateTime Today { get; set; }
    }

    private sealed class Row
    {
        public int Id { get; set; }
        public int DocumentId { get; set; }
        public int EmployeeId { get; set; }
        public int DeputyId { get; set; }
        public string? Name { get; set; }
        public DateTime First { get; set; }
        public DateTime Until { get; set; }
        public DateTime ChangedAt { get; set; }
        public string Notes { get; set; }="";

        internal VacationReplacement ToReplacement(Guid local)
        {
            if (Id<=0 || EmployeeId<=0 || DeputyId<=0 || DocumentId<=0 || Until<=First || ChangedAt==default)
                throw new DocumentRuleException("Не подтверждены ключи и период замещения.");
            return new(local,Id,DocumentId,EmployeeId,DeputyId,Name??"Сотрудник недоступен",
                DateOnly.FromDateTime(First),DateOnly.FromDateTime(Until).AddDays(-1),Notes,ChangedAt,ReplacementState.Saved);
        }
    }

    /// <inheritdoc/>
    public async Task<bool> CanReadAsync(CancellationToken ct) =>
        (await TablePermissions.ReadAsync(sources.Users,Table,ct)).CanSelect;

    /// <inheritdoc/>
    public async Task<ReplacementSnapshot> ReadAsync(int actor,int documentId,int? employeeId,CancellationToken ct)
    {
        if (actor<=0 || documentId<0) throw new DocumentRuleException("Не определён контекст замещения.");
        var permission=await TablePermissions.ReadAsync(sources.Users,Table,ct);
        if (!permission.CanSelect) return new(new(false,false,false),[],false);
        var args=new { Actor=actor,Document=documentId,Employee=employeeId };
        var allowed=(await sources.Users.QueryRequiredAsync<Permission>(SQLQueries.VacationReplacementScope,args,ct))
            .SingleOrDefault() ?? throw new DocumentRuleException("Не подтверждён сотрудник замещения.");
        var rows=documentId==0 ? [] : (await sources.Users.QueryRequiredAsync<Row>(
            SQLQueries.VacationReplacementRows,args,ct)).Select(x=>x.ToReplacement(Guid.NewGuid())).ToImmutableArray();
        return new(new(allowed.CanChange && permission.CanInsert,allowed.CanChange && permission.CanUpdate,
            allowed.CanChange && permission.CanDelete),rows);
    }

    /// <inheritdoc/>
    public async Task<VacationReplacement?> ApplyAsync(DocumentSnapshot<VacationBody> owner,VacationReplacement? before,
        VacationReplacement? after,CancellationToken ct)
    {
        var current=await sources.Actor.VerifyAsync(ct);
        var item=before??after;
        if (item==null || owner.Actor!=current.Id || !owner.HasForm ||
            owner.Type.Code!=VacationDefinition.Code || item.EmployeeId!=owner.Content.Body.EmployeeId ||
            before!=null && (before.DocumentId!=owner.Id || before.Id is not >0 || before.Version==null) ||
            before==null && after?.Id!=null)
            throw new DocumentRuleException("Не удалось подтвердить владельца замещения.");
        var saved=await archive.ReadAsync(owner.Id,ct);
        if (!owner.SameVersion(saved)) throw new DocumentConflictException();
        var scope=new { Actor=current.Id, Document=owner.Id, Employee=item.EmployeeId };
        return await DocumentDb.TransactionAsync<VacationReplacement?>(sources.Users,
            SQLQueries.VacationReplacementScope,scope,async (db,tx)=>
        {
            var permission=await DocumentDb.Permissions(db,tx,Table,ct);
            var rights=await db.QuerySingleOrDefaultWithSqlContextAsync<Permission>(new(
                SQLQueries.VacationReplacementScope,scope,tx,cancellationToken:ct));
            if (rights==null || !rights.CanChange || !permission.CanSelect ||
                !(before==null ? permission.CanInsert : after==null ? permission.CanDelete : permission.CanUpdate))
                throw new DocumentRuleException("Недостаточно прав для изменения замещения.");
            var today=DateOnly.FromDateTime(rights.Today);
            if (before!=null && before.Last<=today) throw new DocumentRuleException("Замещение завершено.");
            var desired=after;
            if (desired==null && before!.First<=today)
            {
                if (!permission.CanUpdate) throw new DocumentRuleException("Сокращение периода недоступно.");
                desired=before with { Last=today };
            }
            desired?.Validate(saved.Content.Body,today,before);
            var args=new DynamicParameters(new { scope.Employee,scope.Document, Deputy=item.DeputyId,
                Id=before?.Id, Stamp=before?.Version,OldStart=before?.First.ToDateTime(TimeOnly.MinValue),
                OldUntil=before?.Until.ToDateTime(TimeOnly.MinValue) });
            args.Add("Note",item.Notes,DbType.AnsiString,size:300);
            if (before!=null && await db.ExecuteScalarWithSqlContextAsync<int>(
                new(SQLQueries.VacationReplacementOriginal,args,tx,cancellationToken:ct))!=1)
                throw new DocumentConflictException();
            if (desired!=null)
            {
                args.Add("Start",desired.First.ToDateTime(TimeOnly.MinValue),DbType.Date);
                args.Add("Until",desired.Until.ToDateTime(TimeOnly.MinValue),DbType.Date);
                if (await db.ExecuteScalarWithSqlContextAsync<int>(
                    new(SQLQueries.VacationReplacementAllowed,args,tx,cancellationToken:ct))!=1)
                    throw new DocumentRuleException("Проверьте доступность сотрудника и пересечения замещений.");
            }
            var sql=desired==null ? SQLQueries.VacationReplacementDelete :
                before==null ? SQLQueries.VacationReplacementInsert : SQLQueries.VacationReplacementUpdate;
            await db.ExecuteWithSqlContextAsync(new(sql,args,tx,cancellationToken:ct));

            // INSTEAD OF и NOCOUNT. Чтение только на штатном пути до commit, после исключения запросов нет.
            var rows=await db.QueryWithSqlContextAsync<Row>(new(
                SQLQueries.VacationReplacementRows,scope,tx,cancellationToken:ct));
            if (desired==null)
            {
                if (rows.Any(x=>x.Id==before!.Id)) throw new DocumentConflictException();
                return null;
            }
            var matches=rows.Where(x=>x.DocumentId==owner.Id && x.EmployeeId==desired.EmployeeId &&
                x.DeputyId==desired.DeputyId && x.Notes==desired.Notes &&
                x.First==desired.First.ToDateTime(TimeOnly.MinValue) && x.Until==desired.Until.ToDateTime(TimeOnly.MinValue) &&
                (before==null || x.Id==before.Id)).ToArray();
            if (matches.Length!=1 || matches[0].Id<=0)
                // Проверка ещё внутри транзакции. Только её владелец знает, подтвердился ли откат.
                throw new InvalidOperationException("Ключ замещения не подтверждён.");
            return matches[0].ToReplacement(item.LocalId);
        },ct);
    }
}
