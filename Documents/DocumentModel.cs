using System.Collections.Immutable;
using System.Globalization;

namespace Clayzor.Lib.Entities.Documents;

/// <summary>Способ выдачи номера по цепочке типов.</summary>
public enum NumberMode
{
    /// <summary>Автогенерации нет.</summary>
    Manual,
    /// <summary>Автогенерация по выбору.</summary>
    Optional,
    /// <summary>Номер выдаёт сервер.</summary>
    Automatic
}

/// <summary>Явное решение пользователя о номере.</summary>
public enum NumberChoice
{
    /// <summary>Сохранить текст номера.</summary>
    Text,
    /// <summary>Выделить один раз при записи.</summary>
    Generate,
    /// <summary>Запись без номера по правилам типа.</summary>
    Without
}

/// <summary>Метаданные из справочника типов. Допуск определяется также для конкретной карточки.</summary>
public sealed record DocumentTypeInfo(int Code,string Title,NumberMode NumberMode,int NumberAlgorithm,
    bool AllowNoNumber,bool HasName,bool AutoDate,bool CreateProtected,byte Similarity,int? ResponseType,
    ImmutableArray<DocumentFieldInfo> Fields,string? Help = null,string? EnglishTitle = null,bool CanGenerate=true)
{
    /// <summary>Сверяет только факты, а не адрес массива в памяти.</summary>
    public bool Same(DocumentTypeInfo other) => this with { Fields=other.Fields } == other && Fields.SequenceEqual(other.Fields);
}

/// <summary>Архивная шапка. Дата документа — календарная.</summary>
public sealed record DocumentHeader(DateOnly Date,string Name,string Number,string Description,NumberChoice Choice)
{
    /// <summary>Одна подпись для формы, вкладки и печати. Для русской локали резервное имя типа — английское.</summary>
    public string Caption(DocumentTypeInfo type,bool isNew,CultureInfo? culture=null)
    {
        var english=type.EnglishTitle?.Trim();
        var kind=type.Title.Trim();
        if ((kind.Length==0 || (culture??CultureInfo.CurrentUICulture).TwoLetterISOLanguageName is "et" or "en") &&
            !string.IsNullOrEmpty(english)) kind=english;
        var name=Name.Trim();
        var title=name.Length>0 ? name : kind.Length>0 ? kind : "Документ";
        if (isNew) return $"{title} (Новый документ)";
        if (!string.IsNullOrWhiteSpace(Number)) title+=$" №{Number}";
        if (Date!=default) title+=" от "+Date.ToString("dd.MM.yyyy",CultureInfo.InvariantCulture);
        if (name.Length>0 && kind.Length>0 && !name.Equals(kind,StringComparison.OrdinalIgnoreCase))
            title+=$" ({kind})";
        return title;
    }

    /// <summary>Проверяет непротиворечивость режима, длину и сохранность уже выданного номера.</summary>
    public void Validate(DocumentTypeInfo type,DocumentHeader? existing)
    {
        if (Name.Length>100 || Number.Length>50 || Description.Length>500 || !DocumentValues.Representable(Number) ||
            Date.Year<1753) throw new DocumentRuleException("Проверьте длину полей шапки, номер и дату.");
        if (!type.HasName && existing==null && Name.Length!=0 ||
            existing is { Number.Length:>0 } && type.NumberMode!=NumberMode.Manual &&
                (Choice!=NumberChoice.Text || Number!=existing.Number))
            throw new DocumentRuleException("Нельзя менять выданный номер или скрытое название.");
        if (!Enum.IsDefined(Choice) || Choice==NumberChoice.Without && !type.AllowNoNumber ||
            Choice==NumberChoice.Generate && (type.NumberMode==NumberMode.Manual || type.NumberMode==NumberMode.Optional && !type.CanGenerate) ||
            string.IsNullOrWhiteSpace(Number) && Choice==NumberChoice.Text ||
            Number.Length!=0 && Choice!=NumberChoice.Text)
            throw new DocumentRuleException("Проверьте режим и значение номера.");
        if (type.NumberMode==NumberMode.Automatic && (existing==null || existing.Number.Length==0) &&
            Choice!=NumberChoice.Generate) throw new DocumentRuleException("Номер назначается автоматически.");
        if (existing!=null && (type.AutoDate && Date!=existing.Date ||
            !type.HasName && Name!=existing.Name ||
            type.NumberMode==NumberMode.Automatic && existing.Number.Length!=0 && Number!=existing.Number))
            throw new DocumentRuleException("Изменились неизменяемые атрибуты документа.");
    }
}

/// <summary>Независимые права на карточку, ЭФ и отдельное описание. Финальное решение остаётся у БД.</summary>
public sealed record DocumentRights(bool Create,bool Attach,bool Edit,bool Description,bool Delete,bool Sign)
{
    /// <summary>Без подтверждения прав форма доступна только для чтения.</summary>
    public static DocumentRights ReadOnly { get; } = new(false,false,false,false,false,false);
}

/// <summary>Метки версии шапки и ЭФ. Нет версии тела у пустой карточки.</summary>
public sealed record DocumentAudit(DateTime? HeaderUtc,DateTime? BodyUtc,int? ChangedBy,string? Editor=null);

/// <summary>Подтверждённое состояние содержимого и зависимостей архива.</summary>
public sealed record ArchiveState(bool Protected,bool HasChildren,bool Exported,bool ImagesComplete,
    ImmutableArray<int> Images,ImmutableArray<int> Persons,string? VerifiedDeletionEffect=null,
    ImmutableArray<int> CardPersons=default)
{
    /// <summary>У нового документа нет сохранённых зависимостей.</summary>
    public static ArchiveState New { get; } = new(false,false,false,true,[],[]);
    /// <summary>Состав изображений и лиц включён в сравнение.</summary>
    public bool Same(ArchiveState other) =>
        this with { Images=other.Images,Persons=other.Persons,CardPersons=other.CardPersons } == other &&
        Images.SequenceEqual(other.Images) && Persons.SequenceEqual(other.Persons) &&
        CardPersons.IsDefault==other.CardPersons.IsDefault && (CardPersons.IsDefault || CardPersons.SequenceEqual(other.CardPersons));
}

/// <summary>Редактируемое содержимое. Все изменения возвращают новое значение.</summary>
public sealed record DocumentContent<T>(DocumentHeader Header,T Body,DocumentLinks Links,DocumentSections Sections) where T:class;

/// <summary>Согласованный снимок документа. ID 0 существует только в режиме создания.</summary>
public sealed record DocumentSnapshot<T>(int Id,int Actor,DocumentTypeInfo Type,DocumentAudit Audit,ArchiveState Archive,
    DocumentValues Values,DocumentContent<T> Content,DocumentSignatures Signs,DocumentRights Rights) where T:class
{
    /// <summary>Электронная форма подтверждена отдельной версией тела.</summary>
    public bool HasForm => Id>0 && Audit.BodyUtc.HasValue;
    /// <summary>Добавление к карточке независимо от создания.</summary>
    public bool CanAttach => Id>0 && !HasForm && Rights.Attach && !Signs.Signed && !(Archive.HasChildren && Archive.Exported);
    /// <summary>Право на тело отдельно от описания и замещений.</summary>
    public bool Editable => Id==0 ? Rights.Create : HasForm ? Rights.Edit && !Signs.Signed : CanAttach;

    /// <summary>Смена прав или любой из областей отменяет прежнее согласие.</summary>
    public bool SameVersion(DocumentSnapshot<T> other) => Id==other.Id && Actor==other.Actor &&
        Audit==other.Audit && Type.Same(other.Type) && Rights==other.Rights && Archive.Same(other.Archive) &&
        Values.Same(other.Values) && Signs.Same(other.Signs) &&
        (Id==0 ? Content.Header.Date==other.Content.Header.Date : Content.Header==other.Content.Header) &&
        Content.Links.Matches(other.Content.Links) && Content.Sections.Matches(other.Content.Sections);

    /// <summary>Проверяет, что чтение относится к нужной карточке и сотруднику.</summary>
    public void Require(int type,int id,int actor)
    {
        if (id<0 || Id!=id || Actor<=0 || Actor!=actor || Type.Code!=type || string.IsNullOrWhiteSpace(Type.Title) ||
            !Enum.IsDefined(Type.NumberMode) || Id>0 && Audit.HeaderUtc==null ||
            Id==0 && Audit.BodyUtc!=null || Content.Links.DocumentId!=Id || !Content.Links.Complete ||
            Content.Sections.Items.Any(x=>x.DocumentId!=Id || x.State!=SectionState.Complete))
            throw new DocumentRuleException("Карточка, версия или область доступа не подтверждена.");
    }
}

/// <summary>Деловое описание. Правила типа могут только сузить общий допуск.</summary>
public sealed partial class DocumentDefinition<T>(DocumentMap<T> map) where T:class
{
    // Дополнительная проверка перечитанной ЭФ при добавлении подписи, отдельно от видимости команды.
    internal bool VerifyContentOnSign { get; init; }

    // Группа полей может быть неизменяемой только у ранее сохранённой ЭФ.
    // Доверенный исходный снимок берётся из сессии и повторного чтения внутри транзакции.
    internal Func<DocumentSnapshot<T>,DocumentContent<T>,IEnumerable<DocumentIssue>>? CheckChanges { get; init; }
    internal IEnumerable<DocumentIssue> ValidateContent(DocumentSnapshot<T> source,DocumentContent<T> input)
    {
        if(Check!=null)foreach(var issue in Check(input))yield return issue;
        if(CheckChanges!=null)foreach(var issue in CheckChanges(source,input))yield return issue;
    }

    // По умолчанию разрешено только точное совпадение типа основания.
    internal string BasisCheck { get; init; } = SQLQueries.DocumentCheckBasis;

    // Дополнительные ограничения типа после проверки версии на том же подключении.
    internal Func<System.Data.Common.DbConnection,System.Data.Common.DbTransaction,DocumentSnapshot<T>,DocumentContent<T>,CancellationToken,Task>? VerifyReferences { get; init; }

    /// <summary>Привязки предметных полей.</summary>
    public DocumentMap<T> Map { get; } = map;
    /// <summary>Дополнительная проверка типа, вызываемая также перед подписью.</summary>
    public Func<DocumentContent<T>,IEnumerable<DocumentIssue>>? Check { get; init; }
    /// <summary>Причина запрета подписи по правилам типа.</summary>
    public Func<DocumentContent<T>,SignatureKind,string?>? RestrictSign { get; init; }
    /// <summary>Явный договор проверенного контура. По умолчанию даже для карточки с изображениями удаление запрещено.</summary>
    public bool VerifiedRemovalWithImages { get; init; }
    /// <summary>Разрешённые поля оснований.</summary>
    public ImmutableArray<BasisRule> Bases { get; init; } = [];
    /// <summary>Заявленные секции в порядке выполнения.</summary>
    public ImmutableArray<string> Sections { get; init; } = [];

    /// <summary>Сверяет полный снимок с паспортом типа.</summary>
    public BoundDocumentMap<T> Bind(DocumentSnapshot<T> snapshot)
    {
        if (snapshot.Type.Code!=Map.Type || !snapshot.Content.Sections.Items.Select(x=>x.Key).SequenceEqual(Sections))
            throw new DocumentRuleException("Состав документа не соответствует типу.");
        var binding=Map.Resolve(snapshot.Type.Fields);
        binding.RequireComposition(this,snapshot.Content);
        return binding;
    }
}

/// <summary>Регистрация типов из точки композиции без рефлексивного поиска.</summary>
public sealed class DocumentRegistry
{
    private readonly Dictionary<int,object> _definitions=[];
    /// <summary>Один код — ровно одно описание.</summary>
    public DocumentRegistry Add<T>(DocumentDefinition<T> definition) where T:class
    {
        if (!_definitions.TryAdd(definition.Map.Type,definition)) throw new DocumentRuleException("Тип уже зарегистрирован.");
        return this;
    }
    /// <summary>Нельзя подменить тип тела при получении зарегистрированной карты.</summary>
    public DocumentDefinition<T> Get<T>(int type) where T:class =>
        _definitions.GetValueOrDefault(type) as DocumentDefinition<T> ?? throw new DocumentRuleException("Описание типа не зарегистрировано.");
}

/// <summary>Ключ сходства на момент согласования. Номер остаётся строкой.</summary>
public sealed record SimilarKey(int Type,int Id,string Number,DateOnly Date,string Persons,byte Condition)
{
    /// <summary>Архивные лица без старых участников формы плюс актуальное множество.</summary>
    public static SimilarKey From<T>(DocumentSnapshot<T> original,DocumentHeader header,DocumentValues values) where T:class
    {
        // Если лицо одновременно относится к архиву и к прежней ЭФ, его запись с Положением 0 остаётся.
        var archive=original.Archive.CardPersons.IsDefault ?
            original.Archive.Persons.Except(original.Values.PersonIds()) : original.Archive.CardPersons;
        var ids=archive.Where(x=>x>0).Union(values.PersonIds()).Order();
        return new(original.Type.Code,original.Id,header.Number,header.Date,
            string.Join(",",ids.Select(x=>x.ToString(CultureInfo.InvariantCulture))),original.Type.Similarity);
    }
}

/// <summary>Кандидат на добавление формы. В диалог попадают только видимые карточки.</summary>
public sealed record SimilarCard(int Id,string Caption,bool CanAttach,DateTime Version);
