using System.Collections.Immutable;
using System.Data;
using System.Data.Common;
using System.Globalization;
using Clayzor.Lib.DALC;
using Dapper;

namespace Clayzor.Lib.Entities.Documents;

public sealed partial class SqlDocumentStore<T>
{
    private sealed class Match
    {
        public int КодДокумента { get; set; }
        public int КодТипаДокумента { get; set; }
        public int? Права { get; set; }
        public int? ЕстьДанные { get; set; }
    }

    private sealed class VisibleMatch
    {
        public int Id { get; set; }
        public DateTime ChangedAt { get; set; }
        public string Name { get; set; }="";
        public string Number { get; set; }="";
        public DateTime? Date { get; set; }
        public bool CanAttach { get; set; }
    }

    /// <inheritdoc/>
    public async Task<ImmutableArray<SimilarCard>> FindSimilarAsync(SimilarKey key,CancellationToken ct)
    {
        var scope=await GetScopeAsync(null,ct);
        return await _sources.Archive.RunDbAsync(SQLQueries.SP_DocumentSimilar,key,async db=>
        {
            using var tx=db.BeginTransaction(IsolationLevel.RepeatableRead);
            var results=await SimilarAsync(db,tx,key,scope.Actor,ct);
            tx.Commit();
            return results;
        });
    }

    private async Task<ImmutableArray<SimilarCard>> SimilarAsync(DbConnection db,DbTransaction tx,
        SimilarKey key,int actor,CancellationToken ct)
    {
        if (key.Type!=Type || key.Persons.Length>100 || key.Persons.Any(x=>x!=',' && !char.IsAsciiDigit(x)) ||
            key.Number.Length>50 || !DocumentValues.Representable(key.Number))
            throw new DocumentRuleException("Не удалось сформировать условия поиска похожих документов.");
        var args=new DynamicParameters();
        args.Add("КодТипаДокумента",Type);
        args.Add("КодДокумента",key.Id);
        args.Add("НомерДокумента",key.Number,DbType.AnsiString,size:50);
        args.Add("ДатаДокумента",key.Date.ToDateTime(TimeOnly.MinValue),DbType.DateTime);
        args.Add("КодыЛиц",key.Persons,DbType.String,size:100);
        args.Add("УсловиеПохожести",key.Condition,DbType.Byte);
        var matches=await db.QueryWithSqlContextAsync<Match>(new(SQLQueries.SP_DocumentSimilar,
            args,tx,commandType:CommandType.StoredProcedure,cancellationToken:ct));
        var allowed=matches.Where(x=>x.Права==1 && x.КодДокумента>0 && x.КодТипаДокумента==Type &&
            x.КодДокумента!=key.Id).ToDictionary(x=>x.КодДокумента);
        if (allowed.Count==0) return [];
        if (allowed.Count>2000) throw new DocumentRuleException("Слишком много совпадений. Уточните реквизиты.");
        var visible=await db.QueryWithSqlContextAsync<VisibleMatch>(new(SQLQueries.DocumentSimilarVisible,
            new { Ids=allowed.Keys.ToArray(),key.Id,Type,Actor=actor },tx,cancellationToken:ct));
        return [..visible.Select(x=>new SimilarCard(x.Id,$"№{x.Number} от {x.Date:dd.MM.yyyy} {x.Name}".Trim(),
            key.Id==0 && x.CanAttach && allowed[x.Id].ЕстьДанные==0 && x.Date.HasValue,x.ChangedAt))];
    }

    private async Task<DocumentSnapshot<T>> RunAsync(DocumentSnapshot<T> original,CancellationToken ct,
        Func<DbConnection,DbTransaction,Scope,DocumentSnapshot<T>,Task<DocumentSnapshot<T>>> action)
    {
        var scope=await GetScopeAsync(original.Actor,ct);
        return await DocumentDb.TransactionAsync(_sources.Archive,SQLQueries.DocumentMetadata,
            new { original.Id, Type,scope.Actor },async (db,tx)=>
            {
                var current=await ReadSnapshotAsync(db,tx,scope,original.Id,true,ct);
                if (!original.SameVersion(current)) throw new DocumentConflictException();
                return await action(db,tx,scope,current);
            },ct);
    }

    /// <inheritdoc/>
    public Task<DocumentSnapshot<T>> WriteAsync(DocumentWrite<T> command,CancellationToken ct) =>
        RunAsync(command.Original,ct,async (db,tx,scope,current)=>
        {
            var input=command.Verify(current,_definition);
            if (_definition.VerifyReferences is {} verify)
                await verify(db,tx,current,input,ct);
            var applyRelated=PrepareRelated==null?null:await PrepareRelated(db,tx,current,input,ct);
            if (command.Similarity is { } key &&
                !command.Candidates.SequenceEqual(await SimilarAsync(db,tx,key,scope.Actor,ct)))
                throw new DocumentConflictException();
            var id=current.Id;
            var header=input.Header;
            if (command.SaveHeader)
            {
                // Режим 2 назначает номер внутри sp_ДокументыДанные_InsUpd. При обновлении номер сохраняется.
                if (header.Choice==NumberChoice.Generate && current.Type.NumberMode==NumberMode.Optional)
                {
                    var generated=await NumberAsync(db,tx,command,ct);
                    header=header with { Number=generated,Choice=NumberChoice.Text };
                }
                id=await SaveHeaderAsync(db,tx,current.Id,Type,header,command.Values,ct);
            }

            var links=input.Links;
            foreach(var removed in links.Removed)
            {
                var visible=await db.ExecuteScalarWithSqlContextAsync<int>(new(_definition.BasisCheck,
                    new { Basis=removed.BasisId,removed.BasisType,Field=removed.FieldId,Type },tx,cancellationToken:ct));
                if (visible!=1) throw new DocumentConflictException();
                await db.ExecuteWithSqlContextAsync(new(SQLQueries.DocumentDeleteLink,new
                {
                    removed.Id,Field=removed.FieldId,Basis=removed.BasisId,Child=id,Stamp=removed.ChangedAt
                },tx,cancellationToken:ct));
            }
            foreach(var added in links.Added)
            {
                var visible=await db.ExecuteScalarWithSqlContextAsync<int>(new(_definition.BasisCheck,
                    new { Basis=added.BasisId,added.BasisType,Field=added.FieldId,Type },tx,cancellationToken:ct));
                if (visible!=1) throw new DocumentConflictException();
                var args=new DynamicParameters();
                args.Add("ParentDocID",added.BasisId);
                args.Add("ChildDocID",id);
                args.Add("FildID",added.FieldId,DbType.Int32);
                args.Add("Result",dbType:DbType.Int32,direction:ParameterDirection.ReturnValue);
                await db.ExecuteWithSqlContextAsync(new(SQLQueries.SP_DocumentLink,args,tx,
                    commandType:CommandType.StoredProcedure,cancellationToken:ct));
                if (args.Get<int?>("Result") is not >0) throw new DocumentRuleException("Не получен ключ связи.");
            }
            List<RowReceipt> receipts=[];
            foreach (var section in _sections)
            {
                var plan=input.Sections.Items.Single(x=>x.Key==section.Key);
                if (!plan.Modified) continue;
                var received=await section.WriteAsync(db,tx,id,scope.Actor,plan,ct);
                if (received.Any(x=>x.Section!=section.Key))
                    throw new DocumentRuleException("Источник вернул ключ другой секции.");
                receipts.AddRange(received);
            }
            var accepted=input.Sections.Accept(id,receipts);
            if(applyRelated!=null)await applyRelated(id);
            var saved=await ReadSnapshotAsync(db,tx,scope,id,true,ct);
            var expected=links.Items.Select(x=>(x.FieldId,x.BasisId)).ToHashSet();
            if (!saved.HasForm || !saved.Values.Same(command.Values) || !accepted.Matches(saved.Content.Sections) ||
                !expected.SetEquals(saved.Content.Links.Items.Select(x=>(x.FieldId,x.BasisId))) ||
                links.Items.Any(x=>x.Id>0 && !saved.Content.Links.Items.Contains(x)) ||
                header.Choice==NumberChoice.Generate && string.IsNullOrWhiteSpace(saved.Content.Header.Number) ||
                header.Choice!=NumberChoice.Generate && saved.Content.Header.Number!=header.Number ||
                saved.Content.Header.Date!=header.Date || saved.Content.Header.Description!=header.Description ||
                saved.Content.Header.Name!=header.Name)
                throw new DocumentRuleException("Результат сохранения отличается от отправленных данных.");
            return saved with { Content=saved.Content with { Sections=accepted } };
        });

    private static async Task<string> NumberAsync(DbConnection db,DbTransaction tx,DocumentWrite<T> command,CancellationToken ct)
    {
        var args=new DynamicParameters();
        args.Add("КодТипаДокумента",command.Original.Type.Code);
        args.Add("ДатаДокумента",command.Input.Header.Date.ToDateTime(TimeOnly.MinValue));
        foreach(var n in new[]{1,2,5}) args.Add("КодЛица"+n,command.Values["КодЛица"+n],DbType.Int32);
        args.Add("Result",dbType:DbType.Int32,direction:ParameterDirection.ReturnValue);
        await db.ExecuteWithSqlContextAsync(new(SQLQueries.SP_DocumentNumber,args,tx,
            commandType:CommandType.StoredProcedure,cancellationToken:ct));
        return args.Get<int?>("Result") is >0 and int value ? value.ToString(CultureInfo.InvariantCulture)
            : throw new DocumentRuleException("Номер не получен.");
    }

    internal static async Task<int> SaveHeaderAsync(DbConnection db,DbTransaction tx,int originalId,
        int type,DocumentHeader header,DocumentValues values,CancellationToken ct)
    {
        var p=new DynamicParameters();
        if (originalId==0) p.Add("КодДокумента",dbType:DbType.Int32,direction:ParameterDirection.Output);
        else p.Add("КодДокумента",originalId,DbType.Int32);
        p.Add("КодТипаДокумента",type);
        p.Add("НазваниеДокумента",header.Name,DbType.String,size:100);
        p.Add("НомерДокумента",header.Number,DbType.AnsiString,size:50);
        p.Add("ДатаДокумента",header.Date.ToDateTime(TimeOnly.MinValue),DbType.DateTime);
        p.Add("Описание",header.Description,DbType.String,size:500);
        values.Bind(p);
        await db.ExecuteWithSqlContextAsync(new(SQLQueries.SP_DocumentSave,p,tx,
            commandType:CommandType.StoredProcedure,cancellationToken:ct));
        var id=originalId==0 ? p.Get<int?>("КодДокумента") : originalId;
        return id is >0 ? id.Value : throw new DocumentRuleException("Не получен постоянный код документа.");
    }

    /// <inheritdoc/>
    public Task<DocumentSnapshot<T>> DescribeAsync(DocumentSnapshot<T> original,string description,CancellationToken ct) =>
        RunAsync(original,ct,async (db,tx,scope,current)=>
        {
            if (!current.HasForm || !current.Rights.Description || description.Length>500)
                throw new DocumentRuleException("Изменить описание нельзя.");
            await db.ExecuteWithSqlContextAsync(new(SQLQueries.DocumentDescription,
                new{ current.Id,Type,Text=description,Stamp=current.Audit.HeaderUtc },tx,cancellationToken:ct));
            var saved=await ReadSnapshotAsync(db,tx,scope,current.Id,true,ct);
            if (saved.Content.Header.Description!=description || !saved.Values.Same(current.Values) ||
                saved.Audit.BodyUtc!=current.Audit.BodyUtc || !current.Content.Links.Matches(saved.Content.Links) ||
                !current.Content.Sections.Matches(saved.Content.Sections) || !current.Signs.Same(saved.Signs))
                throw new DocumentConflictException();
            return saved;
        });

    private async Task<FinancialEffect> EffectAsync(DbConnection db,DbTransaction? tx,int id,int actor,CancellationToken ct)
    {
        var values=await db.QueryWithSqlContextAsync<int>(new(SQLQueries.DocumentFinances,new{Id=id},tx,cancellationToken:ct));
        var complete=_visibility!=null && await _visibility.IsCompleteAsync(db,tx,Type,id,actor,ct);
        return new(complete,[..values],false);
    }

    /// <inheritdoc/>
    public async Task<FinancialEffect> ReadEffectAsync(DocumentSnapshot<T> original,CancellationToken ct)
    {
        var current=await ReadAsync(original.Id,ct);
        if (!original.SameVersion(current)) throw new DocumentConflictException();
        return await _sources.Archive.RunDbAsync(SQLQueries.DocumentFinances,new { original.Id },
            db=>EffectAsync(db,null,original.Id,current.Actor,ct));
    }

    /// <inheritdoc/>
    public Task<DocumentSnapshot<T>> ChangeSignatureAsync(SignatureWrite<T> command,CancellationToken ct) =>
        RunAsync(command.Original,ct,async (db,tx,scope,current)=>
        {
            var effect=command.RemoveId!=null && command.Kind==SignatureKind.Final
                ? await EffectAsync(db,tx,current.Id,scope.Actor,ct) : FinancialEffect.None;
            command.Verify(current,_definition,effect);
            if (command.RemoveId==null && _definition.VerifyReferences is {} verify)
                await verify(db,tx,current,current.Content,ct);
            if (command.RemoveId is int id)
            {
                var fact=current.Signs.RequireRemoval(current.Id,id).Fact;
                await db.ExecuteWithSqlContextAsync(new(SQLQueries.DocumentRevoke,new
                {
                    current.Id, Sign=id,Signer=fact.Actor,Represented=fact.EmployeeFor,
                    Kind=(byte)fact.Kind,Stamp=fact.AtUtc
                },tx,cancellationToken:ct));
            }
            else
                await db.ExecuteWithSqlContextAsync(new(SQLQueries.DocumentSign,new
                {
                    current.Id,scope.Actor,Represented=command.EmployeeFor,Kind=(byte)command.Kind
                },tx,cancellationToken:ct));
            var saved=await ReadSnapshotAsync(db,tx,scope,current.Id,true,ct);
            current.Signs.ConfirmChange(saved.Signs,scope.Actor,command.EmployeeFor,command.Kind,command.RemoveId);
            if (!current.Values.Same(saved.Values) || current.Content.Header!=saved.Content.Header ||
                !current.Content.Sections.Matches(saved.Content.Sections) || !current.Content.Links.Matches(saved.Content.Links))
                throw new DocumentConflictException();
            return saved;
        });

    /// <inheritdoc/>
    public async Task<string?> SignatureTextAsync(DocumentSnapshot<T> signed,SignatureKind kind,CancellationToken ct)
    {
        var employee=await _sources.Actor.CurrentAsync(ct);
        signed.Require(Type,signed.Id,employee.Id);
        if (!signed.HasForm || !signed.Signs.Signed) return null;
        var language=employee.PrefersRussian ? "ru" : employee.Language?.Trim().ToLowerInvariant()=="et" ? "et" : "en";
        return (await _sources.Archive.QueryRequiredAsync<string?>(SQLQueries.DocumentSignMessage,
            new { Type,Actor=employee.Id,Kind=(byte)kind,Language=language },ct)).SingleOrDefault();
    }

    /// <inheritdoc/>
    public Task DeleteFormAsync(DocumentSnapshot<T> original,CancellationToken ct) =>
        RunAsync(original,ct,async (db,tx,scope,current)=>
        {
            if ((!_definition.VerifiedRemovalWithImages && _removal==null) || !current.HasForm || !current.Rights.Delete ||
                !current.Archive.ImagesComplete || current.Archive.Images.IsEmpty || current.Signs.Signed ||
                current.Archive.VerifiedDeletionEffect==null || current.Archive.HasChildren || current.Archive.Exported ||
                !current.Content.Links.Items.IsEmpty)
                throw new DocumentRuleException("Удаление заблокировано до проверки последствий для архива.");
            await db.ExecuteWithSqlContextAsync(new(SQLQueries.DeleteElectronicForm,
                new { current.Id, Type, Stamp=current.Audit.BodyUtc },tx,cancellationToken:ct));
            var result=await ReadSnapshotAsync(db,tx,scope,current.Id,true,ct);
            if (result.HasForm || !result.Archive.Images.SequenceEqual(current.Archive.Images))
                throw new DocumentRuleException("Не подтверждена сохранность изображений и карточки.");
            // Участники удалённой ЭФ переводятся в архивное положение 0, дубли одного лица объединяются.
            if (_removal!=null && (result.Content.Header!=current.Content.Header || result.Archive.Protected ||
                result.Archive.HasChildren || result.Archive.Exported || result.Signs.Signed ||
                !result.Archive.Persons.SequenceEqual(current.Archive.Persons) ||
                !result.Archive.CardPersons.SequenceEqual(current.Archive.Persons) ||
                !current.Content.Links.Matches(result.Content.Links) || !current.Content.Sections.Matches(result.Content.Sections) ||
                !await _removal.CanRemoveAsync(db,tx,Type,current.Id,scope.Actor,null,[..current.Archive.Images],ct)))
                throw new DocumentRuleException("Изменились карточка, связи или зависимые записи. Удаление отменено.");
            return result;
        });
}
