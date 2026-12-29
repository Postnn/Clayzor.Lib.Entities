using System.Collections.Immutable;

namespace Clayzor.Lib.Entities.Documents;

/// <summary>Архивная связь. Сортировки в двух направлениях и версия независимы.</summary>
public sealed record DocumentLink(int Id,int? FieldId,int BasisId,int BasisType,int ChildId,
    int BasisOrder,int ChildOrder,DateTime ChangedAt,int ChangedBy);

/// <summary>Проверенный кандидат для поля основания.</summary>
public sealed record BasisChoice(int Id,int Type);

/// <summary>Разрешённые типы и кратность одного конкретного поля основания.</summary>
public sealed record BasisRule(int FieldId,ImmutableHashSet<int> AllowedTypes,bool Multiple,bool Required=false);

/// <summary>Вершина иерархии типов документов для фильтра показа.</summary>
public sealed record DocumentTypeNode(int Id,int? Parent,int Left,int Right,bool HasForm);

/// <summary>Отбор вытекающих форм не предоставляет право записывать связь.</summary>
public static class DocumentLinkDisplay
{
    /// <summary>Режимы точного совпадения, вхождения и синонима предка.</summary>
    public static bool Show(DocumentTypeNode basis,DocumentTypeNode declared,DocumentTypeNode child,
        IEnumerable<DocumentTypeNode> ancestors,int mode,bool listEnabled) =>
        listEnabled && child.HasForm && mode switch
        {
            0 => basis.Id==declared.Id,
            1 => declared.Left<=basis.Left && declared.Right>=basis.Right,
            3 => declared.Parent!=null && ancestors.Any(x=>x.Left<=basis.Left && x.Right>=basis.Right &&
                x.Parent==declared.Parent),
            _ => false
        };
}

/// <summary>Неизменяемый набор связей. Удалять разрешено только явно изменённые, полностью прочитанные поля.</summary>
public sealed class DocumentLinks
{
    private readonly ImmutableArray<DocumentLink> _original;
    private readonly ImmutableDictionary<int,BasisRule> _rules;
    /// <summary>Документ, для которого загружены основания.</summary>
    public int DocumentId { get; }
    /// <summary>Текущая проекция, включая связи, которые эта форма не изменяет.</summary>
    public ImmutableArray<DocumentLink> Items { get; }
    /// <summary>Подтверждена полнота.</summary>
    public bool Complete { get; }
    /// <summary>Явные удаления по исходным идентификаторам.</summary>
    public IEnumerable<DocumentLink> Removed => _original.Where(x=>!Items.Contains(x));
    /// <summary>Только новые связи.</summary>
    public IEnumerable<DocumentLink> Added => Items.Where(x=>x.Id==0);
    /// <summary>Есть изменения.</summary>
    public bool Modified => Added.Any() || Removed.Any();

    /// <summary>Инициализация из доверенной выборки в одном направлении.</summary>
    public DocumentLinks(int documentId, IEnumerable<DocumentLink> rows,IEnumerable<BasisRule>? rules=null,bool complete=true)
    {
        DocumentId=documentId;
        Complete=complete;
        _rules=(rules??[]).ToImmutableDictionary(x=>x.FieldId);
        Items=_original=[..rows.OrderBy(x=>x.Id)];
        if (documentId<0 || Items.Any(x=>x.Id<=0 || x.ChildId!=documentId || x.BasisId<=0 || x.BasisId==documentId)
            || Items.DistinctBy(x=>x.Id).Count()!=Items.Length || Items.DistinctBy(x=>(x.FieldId,x.BasisId)).Count()!=Items.Length)
            throw new DocumentRuleException("Не подтверждена принадлежность связей.");
    }

    private DocumentLinks(DocumentLinks current,ImmutableArray<DocumentLink> rows)
    {
        DocumentId=current.DocumentId;
        Complete=current.Complete;
        _rules=current._rules;
        _original=current._original;
        Items=rows;
    }

    // Старые неоднозначные связи нельзя молча заменить первой попавшейся записью.
    internal void RequireCardinality()
    {
        foreach (var rule in _rules.Values)
            if (!rule.Multiple && Items.Where(x=>x.FieldId==rule.FieldId).Skip(1).Any())
                throw new FormatException($"Поле основания №{rule.FieldId} допускает один документ. В архиве найдено несколько оснований. Сверьте связи карточки.");
    }

    /// <summary>Подставляет только выбранное поле. Возврат старого основания сохраняет ключ и оба порядка.</summary>
    public DocumentLinks Set(int field,params BasisChoice[] choices)
    {
        RequireCardinality();
        if (!Complete || !_rules.TryGetValue(field,out var rule) || !rule.Multiple && choices.Length>1 ||
            choices.DistinctBy(x=>x.Id).Count()!=choices.Length || choices.Any(x=>x.Id<=0 || x.Id==DocumentId ||
                !rule.AllowedTypes.Contains(x.Type)))
            throw new DocumentRuleException("Неверное поле, количество или тип основания.");
        var rows=Items.Where(x=>x.FieldId!=field).ToList();
        foreach (var choice in choices)
        {
            var existing=_original.SingleOrDefault(x=>x.FieldId==field && x.BasisId==choice.Id);
            if (existing!=null && existing.BasisType!=choice.Type)
                throw new DocumentRuleException("Изменился тип документа-основания.");
            rows.Add(existing ?? new(0,field,choice.Id,choice.Type,DocumentId,0,0,default,0));
        }
        return new(this,[..rows.OrderBy(x=>x.Id)]);
    }

    /// <summary>Сохраняет только явный выбор по объявленным полям.</summary>
    public Dictionary<int,BasisChoice[]> SaveInput() =>
        Added.Concat(Removed).Where(x=>x.FieldId.HasValue).Select(x=>x.FieldId!.Value).Distinct().ToDictionary(
            key=>key,key=>Items.Where(x=>x.FieldId==key).Select(x=>new BasisChoice(x.BasisId,x.BasisType)).ToArray());

    /// <summary>Для сверки доступны только основания, объявленные на этой форме.</summary>
    public IEnumerable<string> ForReview(IReadOnlyDictionary<int,BasisChoice[]> choices)
    {
        foreach (var (key,values) in choices)
            if (_rules.TryGetValue(key,out var rule) && values.All(x=>x.Id>0 && rule.AllowedTypes.Contains(x.Type)))
                yield return $"Основания поля №{key} — {(values.Length==0 ? "снять" : string.Join(", ",values.Select(x=>x.Id)))}";
    }

    /// <summary>Не переносит разрешения и ключи связей из сохранённого ввода.</summary>
    public DocumentLinks RestoreInput(IReadOnlyDictionary<int,BasisChoice[]> choices) =>
        choices.Aggregate(this,(links,field)=>links.Set(field.Key,field.Value));

    /// <summary>Оценивает итоговый набор до записи и на её границе.</summary>
    public IEnumerable<DocumentIssue> Validate()
    {
        if (!Complete) yield return new("links","Связи прочитаны не полностью.");
        foreach (var rule in _rules.Values)
        {
            var values=Items.Where(x=>x.FieldId==rule.FieldId).ToArray();
            if (rule.Required && values.Length==0 || !rule.Multiple && values.Length>1 ||
                values.Any(x=>!rule.AllowedTypes.Contains(x.BasisType)))
                yield return new($"links/{rule.FieldId}","Проверьте основания.");
        }
    }

    internal bool Uses(ImmutableArray<BasisRule> rules) => rules.Length==_rules.Count && rules.All(expected=>
        _rules.TryGetValue(expected.FieldId,out var actual) && actual.Required==expected.Required &&
        actual.Multiple==expected.Multiple && actual.AllowedTypes.SetEquals(expected.AllowedTypes));

    /// <summary>Сравнивает все исходные строки с повторной выборкой, включая чужую вставку и обновление аудита.</summary>
    public bool Matches(DocumentLinks fresh) => Complete && fresh.Complete && DocumentId==fresh.DocumentId &&
        _original.SequenceEqual(fresh.Items) && _rules.Count==fresh._rules.Count && _rules.All(pair=>
            fresh._rules.TryGetValue(pair.Key,out var rule) && pair.Value.Required==rule.Required &&
            pair.Value.Multiple==rule.Multiple && pair.Value.AllowedTypes.SetEquals(rule.AllowedTypes));
}
