using System.Collections.Immutable;
using System.Data;
using System.Data.Common;
using Clayzor.Lib.DALC;
using Dapper;

namespace Clayzor.Lib.Entities.Documents;

/// <summary>Чтение и атомарные операции архивной ЭФ на одном подключении DS_doc.</summary>
public sealed partial class SqlDocumentStore<T> : IDocumentStore<T> where T:class
{
    private readonly DocumentSources _sources;
    private readonly DocumentDefinition<T> _definition;
    private readonly ISqlDocumentSection[] _sections;
    // Подтверждение полноты фильтруемого представления — договор конкретного контура и роли.
    // Без отдельной реализации снятие завершающей подписи остаётся закрытым даже при нуле строк.
    private readonly ISqlFinancialVisibility? _visibility;
    private readonly ISqlRemovalProof? _removal;
    // Состояние относится к одной открытой ЭФ. До DML подтверждаем источник,
    // после выдачи ключа применяем связанную операцию в той же транзакции.
    internal Func<DbConnection,DbTransaction,DocumentSnapshot<T>,DocumentContent<T>,CancellationToken,
        Task<Func<int,Task>?>>? PrepareRelated {get;init;}
    private int Type => _definition.Map.Type;

    /// <inheritdoc/>
    public bool CanVerifyFinancialEffects => _visibility!=null;

    /// <summary>Без позиций не выполняются обращения к таблицам позиций.</summary>
    public SqlDocumentStore(DocumentSources sources,DocumentDefinition<T> definition) : this(sources,definition,[]) { }

    internal SqlDocumentStore(DocumentSources sources,DocumentDefinition<T> definition,ISqlDocumentSection[] sections,
        ISqlFinancialVisibility? visibility=null,ISqlRemovalProof? removal=null)
    {
        _sources=sources;
        _definition=definition;
        _sections=[..sections];
        _visibility=visibility;
        _removal=removal;
        if (!definition.Sections.SequenceEqual(sections.Select(x=>x.Key)))
            throw new DocumentRuleException("Не настроены источники секций.");
    }

    private sealed class TypeData
    {
        public int Code { get; set; }
        public int NumberMode { get; set; }
        public int NumberAlgorithm { get; set; }
        public string Title { get; set; } = "";
        public string? EnglishTitle { get; set; }
        public string Help { get; set; } = "";
        public bool HasName { get; set; }
        public bool AutoDate { get; set; }
        public bool CreateProtected { get; set; }
        public bool CanWrite { get; set; }
        public bool CanNumber { get; set; }
        public bool CanCompare { get; set; }
        public bool CanDescribe { get; set; }
        public bool CanRemove { get; set; }
        public byte Similarity { get; set; }
        public int? ResponseType { get; set; }
        public DateTime Today { get; set; }
    }

    private sealed class FieldData
    {
        public int Id { get; set; }
        public int DocumentType { get; set; }
        public int Kind { get; set; }
        public int Scale { get; set; }
        public int Order { get; set; }
        public bool Required { get; set; }
        public bool Calculated { get; set; }
        public bool Multiple { get; set; }
        public string Column { get; set; } = "";
        public string Label { get; set; } = "";
    }

    private sealed class HeaderData
    {
        public int Id { get; set; }
        public int  Type { get; set; }
        public int  ChangedBy { get; set; }
        public DateTime? Date { get; set; }
        public DateTime? ChangedAt { get; set; }
        public string Name { get; set; } = "";
        public string Number { get; set; } = "";
        public string Description { get; set; } = "";
        public bool Protected { get; set; }
        public bool HasChildren { get; set; }
        public bool Exported { get; set; }
        public bool Printed { get; set; }
    }

    private sealed class AssociatedPerson
    {
        public int Id { get; set; }
        public int Position { get; set; }
    }

    private sealed class SignData
    {
        public int? КодПодписиДокумента { get; set; }
        public int? КодСотрудника { get; set; }
        public int? КодСотрудникаЗА { get; set; }
        public DateTime? Дата { get; set; }
        public string? ТекстПодписи { get; set; }
        public string? ФИО { get; set; }
        public string? ФИОЗА { get; set; }
        public byte? ТипПодписи { get; set; }
        public byte? МожноУдалить { get; set; }

        internal DocumentSignature Row(int documentId)
        {
            if (КодПодписиДокумента==null || Дата==null || КодПодписиДокумента>0 &&
                (ТипПодписи==null || КодСотрудника==null || КодСотрудникаЗА==null))
                throw new DocumentRuleException("Не удалось прочитать все сведения о подписи.");
            return new(new(КодПодписиДокумента.Value,documentId,null,КодСотрудника??0,КодСотрудникаЗА??0,
                DateTime.SpecifyKind(Дата.Value,DateTimeKind.Utc),(SignatureKind)(ТипПодписи??0)),
                ТекстПодписи??"",ФИО??"",ФИОЗА??"",МожноУдалить==1);
        }
    }

    private static readonly IReadOnlyDictionary<short,SignAccess> ElectronicFormAccess =
        new Dictionary<short,SignAccess>
        {
            [-1]=SignAccess.None,
            [0]=SignAccess.Ordinary,
            [1]=SignAccess.Ordinary | SignAccess.Final
            // 2 — обычная или аннулирующая на изображении, не относится к ЭФ.
        };

    private sealed record Scope(int Actor,SigningPerson[] Representatives,TablePermissions Grants);

    private async Task<Scope> GetScopeAsync(int? expected,CancellationToken ct)
    {
        var employee=expected.HasValue ? await _sources.Actor.VerifyAsync(ct) : await _sources.Actor.CurrentAsync(ct);
        if (employee.Id<=0 || expected.HasValue && employee.Id!=expected.Value)
            throw new DocumentRuleException("Не подтверждён сотрудник документа.",true);
        var people=await _sources.Users.QueryRequiredAsync<SigningPerson>(
            SQLQueries.DocumentRepresentatives,new { Actor=employee.Id },ct);
        var access=await TablePermissions.ReadAsync(_sources.Archive,"dbo.ПодписиДокументов",ct);
        return new(employee.Id,[..people],access);
    }

    /// <inheritdoc/>
    public async Task<bool?> PresenceAsync(DocumentSnapshot<T> original,CancellationToken ct)
    {
        if (original.Id<=0 || original.Type.Code!=Type) return null;
        var current=await _sources.Actor.CurrentAsync(ct);
        if (current.Id!=original.Actor) return null;
        var visible=(await _sources.Archive.QueryRequiredAsync<int?>(SQLQueries.DocumentPresence,
            new { original.Id,Type,original.Actor,original.HasForm },ct)).SingleOrDefault();
        return visible.HasValue ? visible==1 && original.Editable : null;
    }

    /// <inheritdoc/>
    public async Task<DocumentSnapshot<T>> ReadAsync(int id,CancellationToken ct)
    {
        if (id<0) throw new DocumentRuleException("Неверный код документа.");
        var scope=await GetScopeAsync(null,ct);
        return await _sources.Archive.RunDbAsync(SQLQueries.DocumentMetadata,new { Id=id,Type,scope.Actor },async db=>
        {
            using var tx=db.BeginTransaction(IsolationLevel.RepeatableRead);
            var result=await ReadSnapshotAsync(db,tx,scope,id,false,ct);
            tx.Commit();
            return result;
        });
    }

    private async Task<DocumentSnapshot<T>> ReadSnapshotAsync(DbConnection db,DbTransaction tx,Scope scope,int id,
        bool writing,CancellationToken ct)
    {
        var args=new { Id=id,Type,scope.Actor };
        var (meta,fields)=await db.QueryMultipleWithSqlContextAsync(
            new(SQLQueries.DocumentMetadata,args,tx,cancellationToken:ct),async sets=>
            {
                var info=(await sets.ReadAsync<TypeData>()).SingleOrDefault()
                    ?? throw new DocumentRuleException("Нет доступа к типу документа или не определена нумерация.",true);
                var rows=(await sets.ReadAsync<FieldData>()).Select(x=>new DocumentFieldInfo(x.Id,x.DocumentType,
                    x.Column,x.Kind,x.Required,x.Scale,x.Calculated,x.Multiple,null,x.Label,x.Order)).ToImmutableArray();
                return (info,rows);
            });
        var mode=(NumberMode)meta.NumberMode;
        var type=new DocumentTypeInfo(meta.Code,meta.Title,mode,meta.NumberAlgorithm,
            mode!=NumberMode.Automatic,meta.HasName,meta.AutoDate,meta.CreateProtected,meta.Similarity,meta.ResponseType,fields,meta.Help,meta.EnglishTitle,meta.CanNumber);
        var map=_definition.Map.Resolve(fields);
        var header=new DocumentHeader(DateOnly.FromDateTime(meta.Today),"","","",
            mode==NumberMode.Automatic?NumberChoice.Generate:NumberChoice.Without);
        DocumentValues values=DocumentValues.Empty;
        var audit=new DocumentAudit(null,null,null);
        var archive=ArchiveState.New;
        var signs=DocumentSignatures.Empty;
        var links=new DocumentLinks(id,[],_definition.Bases);
        var grants=writing ? await DocumentDb.Permissions(db,tx,"dbo.ПодписиДокументов",ct) : scope.Grants;
        if (id>0)
        {
            if (!grants.CanSelect) throw new DocumentRuleException("Невозможно проверить подписи электронной формы.");
            var facts=await db.QueryMultipleWithSqlContextAsync(
                new(SQLQueries.DocumentRead(writing),args,tx,cancellationToken:ct),async sets=>
                {
                    var row=(await sets.ReadAsync<HeaderData>()).SingleOrDefault();
                    if (row==null || row.Type!=Type || row.Id!=id)
                        throw new DocumentRuleException("Карточка недоступна или относится к другому типу.",true,id);
                    if (!row.Date.HasValue || !row.ChangedAt.HasValue)
                        throw new DocumentRuleException("Не заполнены дата или версия карточки.");
                    header=new(DateOnly.FromDateTime(row.Date.Value),row.Name,row.Number,row.Description,
                        string.IsNullOrEmpty(row.Number) ? mode==NumberMode.Automatic ? NumberChoice.Generate : NumberChoice.Without : NumberChoice.Text);
                    var data=(await sets.ReadAsync()).Cast<IDictionary<string,object?>>().SingleOrDefault();
                    DateTime? stamp=null;
                    if (data!=null)
                    {
                        if (data["BodyVersion"] is not DateTime version) throw new DocumentRuleException("Нет версии ЭФ.");
                        stamp=version;
                        values=DocumentValues.Read(data.Where(x=>x.Key!="BodyVersion"));
                    }
                    audit=new(row.ChangedAt,stamp,row.ChangedBy);
                    var associations=(await sets.ReadAsync<AssociatedPerson>()).ToArray();
                    var people=associations.Select(x=>x.Id).Distinct().Order().ToImmutableArray();
                    var card=associations.Where(x=>x.Position==0).Select(x=>x.Id).Distinct().Order().ToImmutableArray();
                    links=new(id,await sets.ReadAsync<DocumentLink>(),_definition.Bases);
                    var images=(await sets.ReadAsync<int>()).ToImmutableArray();
                    var safe=(_definition.VerifiedRemovalWithImages || _removal!=null) && meta.CanRemove && !images.IsEmpty &&
                        !row.Printed && !row.HasChildren && !row.Exported && links.Items.IsEmpty;
                    archive=new(row.Protected,row.HasChildren,row.Exported,_definition.VerifiedRemovalWithImages,
                        images,people,safe ? $"Будет удалена только электронная форма. Карточка и изображения ({images.Length}) сохранятся." : null,card);
                    return (await sets.ReadAsync<SignFact>()).ToArray();
                });
            var parameters=new DynamicParameters();
            parameters.Add("КодДокумента",id);
            parameters.Add("КодИзображенияДокумента",null,DbType.Int32);
            parameters.Add("МожноПодписать",dbType:DbType.Int16,direction:ParameterDirection.Output);
            var history=await db.QueryWithSqlContextAsync<SignData>(new(SQLQueries.SP_DocumentSigns,
                parameters,tx,commandType:CommandType.StoredProcedure,cancellationToken:ct));
            // Dapper буферизовал результат и освободил reader. Выходной параметр нужен и при 0 строк.
            signs=new(id,parameters.Get<short?>("МожноПодписать"),ElectronicFormAccess,
                history.Select(x=>x.Row(id)),facts,scope.Representatives,grants.CanInsert,grants.CanDelete);
        }
        var sections=new List<IDocumentSection>();
        foreach(var section in _sections)
            sections.Add(await section.ReadAsync(db,tx,id,scope.Actor,ct));
        if(_removal!=null && archive.VerifiedDeletionEffect!=null)
        {
            var safe=!archive.Protected && !signs.Signed && audit.BodyUtc.HasValue &&
                await _removal.CanRemoveAsync(db,tx,Type,id,scope.Actor,audit.BodyUtc,[..archive.Images],ct);
            archive=archive with {ImagesComplete=safe,VerifiedDeletionEffect=safe?
                archive.VerifiedDeletionEffect+" Участники электронной формы останутся в карточке.":null};
        }
        var writable=meta.CanWrite && meta.CanCompare;
        var rights=new DocumentRights(writable,
            writable,writable,meta.CanDescribe,archive.VerifiedDeletionEffect!=null && !signs.Signed,grants.CanInsert || grants.CanDelete);
        var snapshot=new DocumentSnapshot<T>(id,scope.Actor,type,audit,archive,values,
            new(header,map.Read(values),links,new([..sections])),signs,rights);
        if (id>0 && !snapshot.HasForm && !snapshot.Signs.Signed)
        {
            // Отсутствие строки фильтруемого представления не доказывает пустоту.
            // Процедура отдельно возвращает Права по видимости и ЕстьДанные по физическому набору.
            // Перепроверяем тот же ключ и версию также при записи под блокировками DocumentRead(true).
            var query=SimilarKey.From(snapshot,header,values) with { Id=0 };
            var match=(await SimilarAsync(db,tx,query,scope.Actor,ct)).SingleOrDefault(x=>x.Id==id);
            if (match==null || !match.CanAttach || match.Version!=audit.HeaderUtc)
                snapshot=snapshot with { Rights=rights with { Attach=false } };
        }
        snapshot.Require(Type,id,scope.Actor);
        _definition.Bind(snapshot);
        return snapshot;
    }
}
