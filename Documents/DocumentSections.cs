using System.Collections.Immutable;
using System.Text.Json;

namespace Clayzor.Lib.Entities.Documents;

/// <summary>Полнота источника позиций.</summary>
public enum SectionState
{
    /// <summary>Чтение ещё не выполнялось.</summary>
    Unloaded,
    /// <summary>Известна только часть набора.</summary>
    Partial,
    /// <summary>Чтение прервано.</summary>
    Failed,
    /// <summary>Достоверный набор, в том числе пустой.</summary>
    Complete
}

/// <summary>Идентичность позиции и исходная версия, отдельно от отображаемых колонок.</summary>
public sealed record DocumentRow<T>(Guid LocalId, int DocumentId, string Section, int? Id, long Version, T Data)
    where T : notnull;

/// <summary>Адрес изменения, предназначенный для сопоставления ответа транзакции с формой.</summary>
public sealed record RowReceipt(string Section, Guid LocalId, int Id, long Version);

/// <summary>Основание ошибки в конкретной коллекции или строке.</summary>
public sealed record DocumentIssue(string Path, string Message, bool Blocks = true, bool Error = true);

/// <summary>Разница строки. Отсутствие Before означает вставку, After — удаление.</summary>
public sealed record RowChange<T>(DocumentRow<T>? Before, DocumentRow<T>? After, int? Index)
    where T : notnull;

/// <summary>Описание для сверки. Только явно перечисленные открытые значения строки и названия полей ввода.</summary>
public sealed record DocumentSectionReview<T>(string Title,Func<T,string> Describe,Func<string,string?>? Column=null)
    where T : notnull;

/// <summary>Инвариантное представление ключа запланированного изменения, без данных строки.</summary>
public sealed record RowAddress(string Section,int Owner,Guid LocalId,int? Key,bool Deleted);

/// <summary>Составная часть документа с собственной семантикой записи.</summary>
public interface IDocumentSection
{
    /// <summary>Стабильный ключ в пределах типа.</summary>
    string Key { get; }
    /// <summary>Владелец позиций.</summary>
    int DocumentId { get; }
    /// <summary>Полнота исходной выборки.</summary>
    SectionState State { get; }
    /// <summary>Есть действия записи.</summary>
    bool Modified { get; }
    /// <summary>Адреса для соотнесения результата со строками.</summary>
    IEnumerable<RowAddress> Changes { get; }
    /// <summary>Ошибки предметной области с адресами.</summary>
    IEnumerable<DocumentIssue> Validate();
    /// <summary>Проверяет исходный состав независимо от локальных ключей другой формы.</summary>
    bool Matches(IDocumentSection current);
    /// <summary>Явные изменения строк без передачи бизнес-правил, настроек грида и полномочий.</summary>
    string SaveInput();
    /// <summary>Принимает только изменения своего набора с совпадающими исходными строками.</summary>
    IDocumentSection RestoreInput(string input);
    /// <summary>Принимает только подтверждённые идентификаторы этой секции.</summary>
    IDocumentSection Accept(int documentId, IReadOnlyList<RowReceipt> receipts);
}

// Применить можно только ввод, происходящий от этого снимка. Повторное чтение может дать новые
// LocalId и новые экземпляры делегатов, поэтому в транзакции план строится заново по свежим правилам.
internal interface ISectionSource
{
    bool Owns(IDocumentSection values);
    IDocumentSection Apply(IDocumentSection values);
    IEnumerable<(string Path,Guid Local,string Column)> Cells();
    IEnumerable<string> ForReview(string? input,IReadOnlyDictionary<string,string> raw);
}

/// <summary>Типизированный набор позиций. Сортировка и фильтр в представлении не меняют его состав.</summary>
public sealed class DocumentSection<T> : IDocumentSection,ISectionSource where T : notnull
{
    private readonly Func<T,T,bool> _same;
    private readonly Func<T,string>? _unique;
    private readonly Func<T,string?>? _validate;
    private readonly bool _ordered;
    // Отдельные адаптеры хранят разреженные номера. Их не надо уплотнять после обычного удаления.
    internal bool SparseOrder {get;init;}
    internal bool Reordered
    {
        get
        {
            if(!SparseOrder || !_ordered)return false;
            var saved=Rows.Where(x=>x.Id!=null).Select(x=>x.LocalId).ToHashSet();
            return !_original.Where(x=>saved.Contains(x.LocalId)).Select(x=>x.LocalId)
                .SequenceEqual(Rows.Take(saved.Count).Select(x=>x.LocalId));
        }
    }
    private readonly object _origin=new();
    private readonly Func<RowChange<T>,string?>? _checkChange;
    private readonly ImmutableArray<string> _columns;
    private readonly DocumentSectionReview<T>? _review;
    private ImmutableArray<DocumentRow<T>> _original { get; init; }

    /// <summary>Ключ набора в документе.</summary>
    public string Key { get; }
    /// <summary>Владелец набора.</summary>
    public int DocumentId { get; }
    /// <summary>Статус чтения.</summary>
    public SectionState State { get; }
    /// <summary>Доступные строки исходного набора плюс явные действия пользователя.</summary>
    public ImmutableArray<DocumentRow<T>> Rows { get; }
    /// <summary>Разница без обращений к БД.</summary>
    public bool Modified => State==SectionState.Complete && Plan().Length!=0;

    /// <inheritdoc/>
    public IEnumerable<RowAddress> Changes => Plan().Select(change=>
    {
        var row=(change.Before??change.After)!;
        return new RowAddress(Key,DocumentId,row.LocalId,row.Id,change.After==null);
    });

    /// <summary>Проверяет принадлежность и ключи до показа содержимого.</summary>
    public DocumentSection(string key, int documentId, SectionState state, IEnumerable<DocumentRow<T>> rows,
        Func<T,T,bool>? same=null, Func<T,string>? unique=null, Func<T,string?>? validate=null, bool ordered=false,
        Func<RowChange<T>,string?>? checkChange=null,ImmutableArray<string> inputColumns=default,
        DocumentSectionReview<T>? review=null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        Key=key;
        DocumentId=documentId;
        State=state;
        _original=Rows=[..rows];
        _same=same ?? EqualityComparer<T>.Default.Equals;
        _unique=unique;
        _validate=validate;
        _ordered=ordered;
        _checkChange=checkChange;
        _review=review;
        _columns=inputColumns.IsDefault ? [] : inputColumns;
        if (_columns.Any(string.IsNullOrWhiteSpace) || _columns.Distinct().Count()!=_columns.Length)
            throw new DocumentRuleException("Не подтверждены колонки ввода секции.");
        if (documentId<0 || Rows.Any(x=>x.Section!=key || x.DocumentId!=documentId || documentId==0 ||
                x.Id is not >0 || x.LocalId==Guid.Empty) ||
            Rows.DistinctBy(x=>x.Id).Count()!=Rows.Length || Rows.DistinctBy(x=>x.LocalId).Count()!=Rows.Length)
            throw new DocumentRuleException($"Чужая или повторная позиция в секции «{key}».");
    }

    private DocumentSection(DocumentSection<T> source,ImmutableArray<DocumentRow<T>> rows)
    {
        if (source.State!=SectionState.Complete) throw new DocumentRuleException("Для изменения необходима полная выборка.");
        _original=source._original;
        Rows=rows;
        DocumentId=source.DocumentId;
        Key=source.Key;
        State=source.State;
        _same=source._same;
        _unique=source._unique;
        _validate=source._validate;
        _ordered=source._ordered;
        SparseOrder=source.SparseOrder;
        _checkChange=source._checkChange;
        _columns=source._columns;
        _review=source._review;
        _origin=source._origin;
    }

    /// <summary>Сопоставляет два варианта ключа при чтении старых позиций.</summary>
    public static int ResolveId(int? id, int? positionId)
    {
        if (id is >0 && positionId is >0 && id!=positionId || id is <0 || positionId is <0)
            throw new DocumentRuleException("Идентификаторы позиции противоречат друг другу.");
        return id is >0 ? id.Value : positionId is >0 ? positionId.Value :
            throw new DocumentRuleException("Отсутствует ключ сохранённой позиции.");
    }

    private int Index(Guid local)
    {
        for (var i=0;i<Rows.Length;i++) if (Rows[i].LocalId==local) return i;
        throw new DocumentRuleException("Позиция не принадлежит этой секции.");
    }

    /// <summary>Один адрес для поля в DOM, черновика и ошибки. После записи ключ определяется владельцем, PK и версией.</summary>
    public string CellKey(Guid local,string column)
    {
        if (!_columns.Contains(column)) throw new DocumentRuleException("Неизвестная колонка позиции.");
        return CellKey(Rows[Index(local)],column);
    }

    private string CellKey(DocumentRow<T> row,string column)
    {
        var rowKey=row.Id is int id ? FormattableString.Invariant($"pk/{id}/{row.Version}") : $"new/{row.LocalId:N}";
        return FormattableString.Invariant($"cell/{DocumentId}/{Uri.EscapeDataString(Key)}/{rowKey}/{Uri.EscapeDataString(column)}");
    }

    IEnumerable<(string Path,Guid Local,string Column)> ISectionSource.Cells() =>
        Rows.SelectMany(row=>_columns.Select(column=>(CellKey(row,column),row.LocalId,column)));

    bool ISectionSource.Owns(IDocumentSection values) => values is DocumentSection<T> set && set._origin==_origin;

    IDocumentSection ISectionSource.Apply(IDocumentSection values) =>
        values is DocumentSection<T> set ? Restore(set.ChangesOnly()) : throw new DocumentConflictException();

    /// <summary>Создаёт локальную строку без присвоения постоянного ключа.</summary>
    public DocumentSection<T> Add(T data) => new(this,Rows.Add(new(Guid.NewGuid(),DocumentId,Key,null,0,data)));

    /// <summary>Меняет только данные, идентичность строки сохраняется.</summary>
    public DocumentSection<T> Update(Guid local,T data)
    {
        var index=Index(local);
        return new(this,Rows.SetItem(index,Rows[index] with { Data=data }));
    }

    /// <summary>Явное удаление одной позиции, включая отмену ещё не записанной вставки.</summary>
    public DocumentSection<T> Remove(Guid local) => new(this,Rows.RemoveAt(Index(local)));

    // Отменяет локальное удаление только неизменённой строки своего исходного снимка.
    internal DocumentSection<T> UndoRemoval(DocumentRow<T> row,ImmutableArray<Guid> order)
    {
        var index=_original.IndexOf(row);
        var position=order.IndexOf(row.LocalId);
        if(State!=SectionState.Complete || position<0 || index<0 || row.Id==null ||
            Rows.Any(x=>x.LocalId==row.LocalId || x.Id==row.Id))throw new DocumentConflictException();
        var current=Rows.Select(x=>x.LocalId).ToHashSet();
        if(!order.Where(current.Contains).SequenceEqual(Rows.Select(x=>x.LocalId)))
            throw new DocumentRuleException("После удаления изменился порядок строк. Сверьте состав.");
        var pos=order.Take(position).Count(current.Contains);
        return new(this,Rows.Insert(pos,_original[index]));
    }

    /// <summary>Переносит после локального ключа. Пустой ключ означает начало.</summary>
    public DocumentSection<T> MoveAfter(Guid local,Guid after)
    {
        if (!_ordered || local==after) throw new DocumentRuleException("Недопустимая перестановка.");
        var from=Index(local);
        var to=after==Guid.Empty ? 0 : Index(after)+1;
        return new(this,Rows.RemoveAt(from).Insert(to>from ? to-1 : to, Rows[from]));
    }

    /// <summary>Копирует только явно указанные данные. Все ключи и аудит сбрасываются.</summary>
    public DocumentSection<T> Copy(Func<T,T> copy)
    {
        if (State!=SectionState.Complete) throw new DocumentRuleException("Состав не загружен.");
        var result=new DocumentSection<T>(Key,0,State,[],_same,_unique,_validate,_ordered,_checkChange,_columns)
            {SparseOrder=SparseOrder};
        return Rows.Aggregate(result,(current,row)=>current.Add(copy(row.Data)));
    }

    /// <summary>План по исходному снимку. Для снятия ограничения уникальности сначала идут удаления.</summary>
    public ImmutableArray<RowChange<T>> Plan()
    {
        if (State!=SectionState.Complete) throw new DocumentRuleException("Состав секции не подтверждён.");
        var before=_original.Select((x,i)=>(x,i)).ToDictionary(x=>x.x.LocalId);
        var ids=Rows.Select(x=>x.LocalId).ToHashSet();
        var changes=ImmutableArray.CreateBuilder<RowChange<T>>();
        var renumber=Reordered;
        foreach (var old in _original.Where(x=>!ids.Contains(x.LocalId))) changes.Add(new(old,null,null));
        for (var i=0;i<Rows.Length;i++)
        {
            var row=Rows[i];
            if (!before.TryGetValue(row.LocalId,out var old)) changes.Add(new(null,row,_ordered?i:null));
            else if (!_same(row.Data,old.x.Data) || renumber || !SparseOrder && _ordered && old.i!=i)
                changes.Add(new(old.x,row,_ordered?i:null));
        }
        return changes.ToImmutable();
    }

    /// <inheritdoc/>
    public IEnumerable<DocumentIssue> Validate()
    {
        if (State!=SectionState.Complete)
        {
            yield return new(Key,"Для сохранения загрузите все позиции.");
            yield break;
        }
        if (_checkChange!=null)
            foreach (var change in Plan())
                if (_checkChange(change) is {} reason)
                    yield return new($"{Key}/{(change.After??change.Before)!.LocalId:N}",reason);
        HashSet<string> keys=[];
        foreach (var row in Rows)
        {
            var path=$"{Key}/{row.LocalId:N}";
            if (_unique!=null && !keys.Add(_unique(row.Data))) yield return new(path,"Повторная позиция.");
            if (_validate?.Invoke(row.Data) is { } problem) yield return new(path,problem);
        }
    }

    /// <inheritdoc/>
    public bool Matches(IDocumentSection current)
    {
        if (current is not DocumentSection<T> other || other.Key!=Key || other.DocumentId!=DocumentId ||
            State!=SectionState.Complete || other.State!=State || _original.Length!=other.Rows.Length) return false;
        var rows=other.Rows.ToDictionary(x=>x.Id!.Value);
        return _original.Select((row,i)=>rows.TryGetValue(row.Id!.Value,out var actual) && actual.Version==row.Version &&
            _same(row.Data,actual.Data) && (!_ordered || other.Rows[i].Id==row.Id)).All(x=>x);
    }

    private sealed record Draft(string Key,int Owner,DocumentRow<T>[] Source,DocumentRow<T>[] Rows,int[] Removed);

    /// <inheritdoc/>
    public string SaveInput() => JsonSerializer.Serialize(ChangesOnly());

    private Draft ChangesOnly() => new(Key,DocumentId,[.._original],[..Rows],
        [..Plan().Where(x=>x.After==null).Select(x=>x.Before!.Id!.Value)]);

    /// <inheritdoc/>
    public IDocumentSection RestoreInput(string input) =>
        Restore(JsonSerializer.Deserialize<Draft>(input) ?? throw new DocumentConflictException());

    IEnumerable<string> ISectionSource.ForReview(string? input,IReadOnlyDictionary<string,string> raw)
    {
        if (_review==null || State!=SectionState.Complete) yield break;
        // Архив уже мог перейти на другую версию. Строим план на прежнем основании только для
        // вывода. Сам этот набор не имеет общего происхождения с редактируемыми данными сессии.
        var local=this;
        if (input!=null)
        {
            var draft=JsonSerializer.Deserialize<Draft>(input)??throw new DocumentConflictException();
            if (draft.Owner!=DocumentId || draft.Key!=Key || draft.Source==null) throw new DocumentConflictException();
            local=new DocumentSection<T>(Key,DocumentId,State,draft.Source,_same,_unique,_validate,
                _ordered,_checkChange,_columns,_review){SparseOrder=SparseOrder}.Restore(draft);
        }
        string Address(DocumentRow<T> row) => row.Id is int id ? $"строка {id}" : $"новая строка {local.Index(row.LocalId)+1}";
        foreach(var change in local.Plan())
        {
            var row=(change.After??change.Before)!;
            var action=change.Before==null ? "добавление" : change.After==null ? "удаление" :
                _same(change.Before.Data,change.After.Data) ? "перемещение" : "изменение";
            var position=change.Index is int i ? $", позиция {i+1}" : "";
            yield return $"{_review.Title}, {Address(row)}, {action}{position}, {_review.Describe(row.Data)}";
        }
        if (_review.Column==null || raw.Count==0) yield break;
        foreach(var row in local.Rows)
            foreach(var column in _columns)
                if (raw.TryGetValue(CellKey(row,column),out var text) && _review.Column(column) is {} label)
                    yield return $"{_review.Title}, {Address(row)}, непринятый ввод ({label}) — {text}";
    }

    private DocumentSection<T> Restore(Draft draft)
    {
        if (State!=SectionState.Complete || draft.Key!=Key || draft.Owner!=DocumentId ||
            draft.Rows==null || draft.Source==null || draft.Removed==null ||
            !Matches(new DocumentSection<T>(Key,DocumentId,State,draft.Source)))
            throw new DocumentConflictException();
        var original=draft.Source.ToDictionary(x=>x.Id!.Value);
        var found=new HashSet<int>();
        var local=new HashSet<Guid>();
        foreach(var row in draft.Rows)
        {
            if (row.Section!=Key || row.DocumentId!=DocumentId || row.LocalId==Guid.Empty || !local.Add(row.LocalId) ||
                row.Id==null && (row.Version!=0 || draft.Source.Any(x=>x.LocalId==row.LocalId)) ||
                row.Id is int id && (!original.TryGetValue(id,out var before) || before.Version!=row.Version ||
                    before.LocalId!=row.LocalId || !found.Add(id))) throw new DocumentConflictException();
        }
        // Отсутствие строки в отфильтрованном виде никогда не заменяет явный список удалений.
        if (draft.Removed.Distinct().Count()!=draft.Removed.Length ||
            !original.Keys.Except(found).ToHashSet().SetEquals(draft.Removed)) throw new DocumentConflictException();
        var baseline=_original.Select(row=>row with { LocalId=original[row.Id!.Value].LocalId }).ToImmutableArray();
        if (!_ordered && !draft.Source.Where(row=>found.Contains(row.Id!.Value)).Select(row=>row.Id)
            .SequenceEqual(draft.Rows.Where(row=>row.Id!=null).Select(row=>row.Id)))
            throw new DocumentConflictException();
        var result=new DocumentSection<T>(this,[..draft.Rows]) { _original=baseline };
        if (result.Validate().FirstOrDefault(x=>x.Blocks) is {} issue) throw new DocumentRuleException(issue.Message);
        return result;
    }

    /// <inheritdoc/>
    public IDocumentSection Accept(int documentId,IReadOnlyList<RowReceipt> receipts)
    {
        if (documentId<=0 || DocumentId!=0 && documentId!=DocumentId) throw new DocumentRuleException("Изменился владелец секции.");
        var result=receipts.Where(x=>x.Section==Key).ToDictionary(x=>x.LocalId);
        var pending=Plan().Where(x=>x.After!=null).Select(x=>x.After!.LocalId).ToHashSet();
        if (!pending.SetEquals(result.Keys)) throw new DocumentRuleException("Получены не все ключи позиций.");
        return new DocumentSection<T>(Key,documentId,State,Rows.Select(row=>
        {
            if (!result.TryGetValue(row.LocalId,out var saved)) return row;
            if (saved.Id<=0 || row.Id!=null && row.Id!=saved.Id)
                throw new DocumentRuleException("Не подтверждён ключ позиции.");
            return row with { DocumentId=documentId, Id=saved.Id, Version=saved.Version };
        }),_same,_unique,_validate,_ordered,_checkChange,_columns,_review){SparseOrder=SparseOrder};
    }
}

/// <summary>Набор независимых секций с заданным порядком исполнения.</summary>
public sealed class DocumentSections
{
    /// <summary>Нет позиций у данного типа.</summary>
    public static DocumentSections None { get; } = new();
    /// <summary>Типизированные наборы в порядке команды.</summary>
    public ImmutableArray<IDocumentSection> Items { get; }
    /// <summary>Изменения в любом наборе.</summary>
    public bool Modified => Items.Any(x=>x.Modified);

    /// <summary>Проверяет уникальность ключей.</summary>
    public DocumentSections(params IDocumentSection[] sections)
    {
        if (sections.DistinctBy(x=>x.Key).Count()!=sections.Length) throw new DocumentRuleException("Повторная секция.");
        Items=[..sections];
    }

    /// <summary>Получает именно указанный тип строк.</summary>
    public DocumentSection<T> Get<T>(string key) where T:notnull =>
        Items.SingleOrDefault(x=>x.Key==key) as DocumentSection<T> ?? throw new DocumentRuleException("Неизвестный тип секции.");

    /// <summary>Меняет один набор без потери остальных.</summary>
    public DocumentSections With<T>(DocumentSection<T> replacement) where T:notnull
    {
        var old=Get<T>(replacement.Key);
        if (!((ISectionSource)old).Owns(replacement))
            throw new DocumentRuleException("Изменения не принадлежат исходному набору.");
        return new([..Items.Replace(old,replacement)]);
    }

    internal void RequireOrigin(DocumentSections proposed)
    {
        if (Items.Length!=proposed.Items.Length || Items.Zip(proposed.Items).Any(pair=>
            pair.First is not ISectionSource source || !source.Owns(pair.Second)))
            throw new DocumentRuleException("Нельзя менять источник или правила секции.");
    }

    internal DocumentSections Apply(DocumentSections proposed)
    {
        if (Items.Length!=proposed.Items.Length) throw new DocumentConflictException();
        return new([..Items.Zip(proposed.Items).Select(x=>((ISectionSource)x.First).Apply(x.Second))]);
    }

    internal bool OwnsCell(string path) => Items.OfType<ISectionSource>().Any(s=>s.Cells().Any(c=>c.Path==path));

    internal string? TransferCell(string path,DocumentSections accepted)
    {
        foreach (var (before,after) in Items.Zip(accepted.Items))
        {
            var cell=((ISectionSource)before).Cells().SingleOrDefault(c=>c.Path==path);
            if (cell.Path!=null && before.Key==after.Key)
                return ((ISectionSource)after).Cells().SingleOrDefault(c=>c.Local==cell.Local && c.Column==cell.Column).Path;
        }
        return null;
    }

    /// <summary>Сверяет исходный состав с повторно прочитанным состоянием.</summary>
    public bool Matches(DocumentSections fresh) => Items.Length==fresh.Items.Length &&
        Items.Zip(fresh.Items).All(x=>x.First.Matches(x.Second));

    /// <summary>Сохраняет только изменённые полные наборы.</summary>
    public Dictionary<string,string> SaveInput() => Items.Where(x=>x.Modified).ToDictionary(x=>x.Key,x=>x.SaveInput());

    /// <summary>Проекция неизвестной операции по правилам текущей формы. Не возвращает строки для записи.</summary>
    public IEnumerable<string> ForReview(IReadOnlyDictionary<string,string> drafts,IReadOnlyDictionary<string,string> raw) =>
        Items.SelectMany(section=>((ISectionSource)section).ForReview(drafts.GetValueOrDefault(section.Key),raw));

    /// <summary>Восстанавливает наборы на проверенном исходном снимке.</summary>
    public DocumentSections RestoreInput(IReadOnlyDictionary<string,string> drafts)
    {
        if (drafts.Keys.Any(key=>!Items.Any(x=>x.Key==key))) throw new DocumentConflictException();
        return new([..Items.Select(x=>drafts.TryGetValue(x.Key,out var value) ? x.RestoreInput(value) : x)]);
    }

    /// <summary>Принимает выданные в одной транзакции ключи в новый снимок.</summary>
    public DocumentSections Accept(int id,IReadOnlyList<RowReceipt> receipts)
    {
        if (receipts.Any(r=>!Items.Any(x=>x.Key==r.Section))) throw new DocumentRuleException("Ключ чужой секции.");
        return new([..Items.Select(x=>x.Accept(id,receipts))]);
    }
}

/// <summary>Проекция по основанию. Не входит в набор секций, не производит операций записи.</summary>
public sealed class BasisProjection<T>
{
    private long _generation;
    /// <summary>Строки только последнего основания.</summary>
    public ImmutableArray<T> Rows { get; private set; } = [];

    /// <summary>Смена основания отменяет результат даже при игнорировании токена источником.</summary>
    public async Task LoadAsync(int? basis, Func<int,CancellationToken,Task<IEnumerable<T>>> read,CancellationToken ct)
    {
        var generation=Interlocked.Increment(ref _generation);
        Rows=[];
        if (basis is not >0) return;
        try
        {
            var rows=await read(basis.Value,ct);
            if (generation==_generation && !ct.IsCancellationRequested) Rows=[..rows];
        }
        catch (Exception) when (generation!=_generation || ct.IsCancellationRequested) { }
    }
}
