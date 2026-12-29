using System.Collections.Immutable;

namespace Clayzor.Lib.Entities.Documents;

/// <summary>Назначение поля. Пустое имя столбца само по себе ничего не разрешает.</summary>
public enum FieldPurpose
{
    /// <summary>Хранимый реквизит.</summary>
    Value,
    /// <summary>Связь с документом.</summary>
    Basis,
    /// <summary>Владелец позиций.</summary>
    Section,
    /// <summary>Вычисляемое значение без записи.</summary>
    Computed
}

/// <summary>Структурные метаданные поля, без SQL или адресов из справочника.</summary>
public sealed record DocumentFieldInfo(int Id, int DocumentType, string Column, int Kind, bool Required,
    int Scale = -1, bool Calculated = false, bool Multiple = false, int? Size = null, string Label = "", int Order = 0);

/// <summary>Явное сопоставление одного элемента предметного типа.</summary>
public sealed class DocumentField<T> where T : class
{
    private readonly Func<T,object?>? _get;
    private readonly Func<T,object?,T>? _set;
    private readonly DocumentValues.Slot? _slot;
    private readonly Type? _type;
    private readonly int _kind;
    private readonly bool _multiple;
    private readonly bool? _required;
    private readonly int _scale;

    private DocumentField(int id, string column, int kind, FieldPurpose purpose, bool multiple, bool? required,
        int scale, Type? type, Func<T,object?>? get, Func<T,object?,T>? set)
    {
        if (id<=0 || kind<=0 || !Enum.IsDefined(purpose)) throw new DocumentRuleException("Некорректное описание поля.");
        Id=id;
        Purpose=purpose;
        _kind=kind;
        _multiple=multiple;
        _required=required;
        _scale=scale;
        _type=type;
        _get=get;
        _set=set;
        if (purpose==FieldPurpose.Value && (!DocumentValues.Layout.TryGetValue(column,out _slot) ||
            type==null || !_slot.CanMap(type) || type.IsValueType && Nullable.GetUnderlyingType(type)==null ||
            scale < -1 || scale>_slot.Scale))
            throw new DocumentRuleException($"Несовместимый тип или масштаб поля {id}.");
    }

    /// <summary>Код логического поля.</summary>
    public int Id { get; }
    /// <summary>Способ хранения.</summary>
    public FieldPurpose Purpose { get; }

    /// <summary>Задаёт обе стороны привязки через одно проверенное имя.</summary>
    public static DocumentField<T> Bind<TValue>(int id,string column,int kind,Func<T,TValue> get,
        Func<T,TValue,T> set,bool? required=null,int scale=-1,bool review=false) =>
        new(id,column,kind,FieldPurpose.Value,false,required,scale,typeof(TValue),x=>get(x),(x,v)=>set(x,(TValue)v!)) { Review=review };

    internal bool Review { get; private init; }

    /// <summary>Явно объявляет основание, позиции или вычисляемый реквизит.</summary>
    public static DocumentField<T> NonScalar(int id,int kind,FieldPurpose purpose,bool multiple=false) =>
        new(id,"",kind,purpose,multiple,null,-1,null,null,null);

    internal string? SectionKey { get; private init; }
    internal Func<DocumentContent<T>,bool>? HasValue { get; private init; }

    /// <summary>Привязывает поле метаданных к конкретному ключу и CLR-типу полного набора.</summary>
    public static DocumentField<T> Section<TRow>(int id,int kind,string key) where TRow:notnull =>
        Section<TRow>(id,kind,key,usesDocumentKey:false);

    /// <summary>Привязывает секцию с явно объявленным ожиданием колонки ключа документа.</summary>
    public static DocumentField<T> Section<TRow>(int id,int kind,string key,bool usesDocumentKey) where TRow:notnull =>
        new(id,"",kind,FieldPurpose.Section,true,null,-1,null,null,null)
        {
            SectionKey=key,UsesDocumentKey=usesDocumentKey,
            HasValue=input=>!input.Sections.Get<TRow>(key).Rows.IsEmpty
        };

    /// <summary>Проекция не имеет физической колонки. Наличие значения определяет владелец расчёта.</summary>
    public static DocumentField<T> Computed(int id,int kind,Func<DocumentContent<T>,bool> hasValue) =>
        new(id,"",kind,FieldPurpose.Computed,false,null,-1,null,null,null) { HasValue=hasValue };

    // Владелец секции хранится в ключе документа, вне скалярного вектора.
    private bool UsesDocumentKey {get;init;}
    internal bool UsesOwner(DocumentFieldInfo info) => UsesDocumentKey && Purpose==FieldPurpose.Section &&
        SectionKey!=null && info.Id==Id && info.Column=="КодДокумента";

    internal void Check(DocumentFieldInfo info)
    {
        if ((UsesDocumentKey?!UsesOwner(info):info.Column!=(_slot?.Name??"")) || info.Kind!=_kind || info.Multiple!=_multiple ||
            info.Scale!=_scale || info.Calculated!=(Purpose==FieldPurpose.Computed) ||
            _required.HasValue && info.Required!=_required ||
            info.Size.HasValue && info.Size!=_slot?.Size)
            throw new DocumentRuleException($"Договор поля {Id} отличается от метаданных.");
    }

    internal T Read(T body, DocumentValues data) =>
        _slot==null ? body : _set!(body,_slot.ToField(data[_slot.Name],_type!));

    internal DocumentValues Write(T body,DocumentValues values)
    {
        if (_slot==null) return values;
        var raw=_slot.FromField(_get!(body));
        if (raw is decimal amount && _scale>=0 && decimal.Round(amount,_scale)!=amount)
            throw new DocumentRuleException($"Слишком много десятичных знаков в поле {Id}.");
        return values.With(_slot.Name,raw);
    }

    internal object? ReadInput(T body) => _get?.Invoke(body);

    internal bool Empty(T body) => _get!=null && _get(body) is null or "";
}

/// <summary>Описание типа. Не зависит от UI, подключения или текущего сотрудника.</summary>
public sealed class DocumentMap<T>(int type, Func<T> initial, params DocumentField<T>[] fields) where T : class
{
    private readonly ImmutableArray<DocumentField<T>> _fields = [..fields];
    /// <summary>Код типа документа.</summary>
    public int Type { get; } = type>0 ? type : throw new DocumentRuleException("Не задан тип документа.");

    /// <summary>Отвергает неполные и неоднозначные метаданные до построения команды.</summary>
    public BoundDocumentMap<T> Resolve(IEnumerable<DocumentFieldInfo> input)
    {
        var index = new Dictionary<int,DocumentFieldInfo>();
        HashSet<string> columns = new(StringComparer.Ordinal);
        HashSet<int> declared=[];
        foreach (var row in input)
        {
            if (row.Id<=0 || row.DocumentType!=Type || !index.TryAdd(row.Id,row) ||
                row.Column.Length!=0 && !_fields.Any(f=>f.UsesOwner(row)) && (!columns.Add(row.Column) || !DocumentValues.Layout.ContainsKey(row.Column)))
                throw new DocumentRuleException("Неверный тип, код или повторное использование колонки.");
        }
        foreach (var field in _fields)
        {
            if (!declared.Add(field.Id) || !index.TryGetValue(field.Id,out var info))
                throw new DocumentRuleException($"Не найдено однозначное описание поля {field.Id}.");
            field.Check(info);
        }
        if (index.Values.Any(x=>!declared.Contains(x.Id) &&
            (x.Required || x.Calculated || x.Multiple || x.Column.Length==0)))
            throw new DocumentRuleException("Присутствует неизвестное поле, сохранность которого не подтверждена.");
        return new(initial,_fields,index.ToImmutableDictionary());
    }
}

/// <summary>Сверенная карта текущей версии. Запись строится поверх полного оригинала.</summary>
public sealed class BoundDocumentMap<T> where T : class
{
    private readonly Func<T> _initial;
    private readonly ImmutableArray<DocumentField<T>> _fields;
    internal BoundDocumentMap(Func<T> initial,ImmutableArray<DocumentField<T>> fields,ImmutableDictionary<int,DocumentFieldInfo> info)
    {
        _initial=initial;
        _fields=fields;
        Fields=info;
    }

    /// <summary>Метаданные для обязательности и отображения.</summary>
    public ImmutableDictionary<int,DocumentFieldInfo> Fields { get; }
    /// <summary>Каждый документ прочитан в новый экземпляр, включая пустые значения.</summary>
    public T Read(DocumentValues data) => _fields.Aggregate(_initial(),(body,field)=>field.Read(body,data));
    /// <summary>Скрытые непривязанные колонки остаются неизменными.</summary>
    public DocumentValues Write(T body,DocumentValues original) =>
        _fields.Aggregate(original,(values,field)=>field.Write(body,values));

    internal void RequireComposition(DocumentDefinition<T> definition,DocumentContent<T> input)
    {
        var sections=_fields.Where(x=>x.Purpose==FieldPurpose.Section).ToArray();
        var bases=_fields.Where(x=>x.Purpose==FieldPurpose.Basis).ToArray();
        if (definition.Sections.Distinct().Count()!=sections.Length ||
            !definition.Sections.Order(StringComparer.Ordinal).SequenceEqual(sections.Select(x=>x.SectionKey).Order(StringComparer.Ordinal)) ||
            sections.Any(x=>string.IsNullOrWhiteSpace(x.SectionKey) || x.HasValue==null) ||
            _fields.Any(x=>x.Purpose==FieldPurpose.Computed && x.HasValue==null) ||
            definition.Bases.Length!=bases.Length ||
            bases.Any(x=>definition.Bases.Count(b=>b.FieldId==x.Id && b.Multiple==Fields[x.Id].Multiple &&
                b.AllowedTypes.Count>0 && b.AllowedTypes.All(id=>id>0))!=1) ||
            !input.Links.Uses(definition.Bases))
            throw new DocumentRuleException("Не подтверждены привязки секций, оснований или вычислений.");
        input.Links.RequireCardinality();
        // Проверяем тип и состав даже необязательных наборов до открытия формы.
        foreach (var section in sections) _=section.HasValue!(input);
    }

    /// <summary>Проверяет обязательность всего агрегата по метаданным на момент команды.</summary>
    public IEnumerable<int> Missing(DocumentContent<T> input)
    {
        foreach (var field in _fields.Where(x=>Fields[x.Id].Required))
        {
            var empty=field.Purpose switch
            {
                FieldPurpose.Value=>field.Empty(input.Body),
                FieldPurpose.Basis=>!input.Links.Items.Any(x=>x.FieldId==field.Id),
                _=>field.HasValue?.Invoke(input)!=true
            };
            if (empty) yield return field.Id;
        }
    }

    /// <summary>Только объявленные поля ввода для сверки. Не раскрывает скрытые колонки полного вектора.</summary>
    public IEnumerable<string> ForReview(T body,Func<int,string?>? raw=null)
    {
        foreach (var field in _fields.Where(x=>x.Review))
        {
            var label=Fields[field.Id].Label;
            var name=string.IsNullOrWhiteSpace(label) ? $"Реквизит №{field.Id}" : label;
            var value=field.ReadInput(body) switch
            {
                null or ""=>"не заполнено",
                bool flag=>flag ? "да" : "нет",
                DateOnly date=>date.ToString("dd.MM.yyyy",System.Globalization.CultureInfo.InvariantCulture),
                var input=>input.ToString()
            };
            yield return $"{name} — {value}";
            if (raw?.Invoke(field.Id) is {} text) yield return $"Непринятый ввод ({name}) — {text}";
        }
    }

    /// <summary>Коды незаполненных скалярных реквизитов.</summary>
    public IEnumerable<int> Missing(T body) => _fields.Where(x=>Fields[x.Id].Required && x.Empty(body)).Select(x=>x.Id);
}
