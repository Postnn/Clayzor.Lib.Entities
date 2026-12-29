using System.Collections.Immutable;

namespace Clayzor.Lib.Entities.Documents;

/// <summary>Исходная команда одного редактора.</summary>
public enum DocumentIntent
{
    /// <summary>Принять и закрыть.</summary>
    Ok,
    /// <summary>Сохранить с перечитыванием.</summary>
    Apply,
    /// <summary>Присоединить ЭФ к открытой пустой карточке.</summary>
    Attach,
    /// <summary>Подписать после подтверждённых изменений.</summary>
    Sign,
    /// <summary>Завершить.</summary>
    Finish,
    /// <summary>Снять одну подпись.</summary>
    Revoke,
    /// <summary>Удалить только ЭФ при известном результате.</summary>
    DeleteForm,
    /// <summary>Изменить только архивное описание.</summary>
    Description
}

/// <summary>Состояние отдельной команды. Повтор записи возможен только при доказанном отказе.</summary>
public enum DocumentOutcome
{
    /// <summary>Все требуемые фазы подтверждены.</summary>
    Accepted,
    /// <summary>Данные уже соответствуют запросу.</summary>
    Unchanged,
    /// <summary>Пользователь не подтвердил действие.</summary>
    Cancelled,
    /// <summary>До записи либо после подтверждённого отката.</summary>
    Refused,
    /// <summary>Другой сотрудник или окно изменили документ.</summary>
    Conflict,
    /// <summary>Ранее выполненные фазы сохранены.</summary>
    Partial,
    /// <summary>Запись подтверждена, но последующее чтение не состоялось.</summary>
    ReadFailed,
    /// <summary>Необходимо независимое установление результата.</summary>
    Unknown
}

/// <summary>Результат с принятой идентичностью и отдельным подтверждением подписи.</summary>
public sealed record DocumentResult(DocumentOutcome Outcome, int Id, string? Message=null,
    bool CoreSaved=false,bool SignatureSaved=false,Exception? Failure=null)
{
    /// <summary>Только полный успех допускает штатное закрытие.</summary>
    public bool Succeeded => Outcome==DocumentOutcome.Accepted;
}

/// <summary>Отличает потерю ответа от подтверждённого отката на границе БД.</summary>
public sealed class DocumentWriteException(string message,bool uncertain,Exception inner)
    : Exception(message,inner)
{
    /// <summary>Нет надёжного подтверждения результата.</summary>
    public bool Uncertain { get; } = uncertain;
}

/// <summary>Вопросы без открытой транзакции. Решение принадлежит одному продолжению команды.</summary>
public interface IDocumentQuestions
{
    /// <summary>Представление времени для согласия. Если у получателя нет зоны, UTC указан явно.</summary>
    string EventTime(DateTime utc) => utc.ToString("dd.MM.yyyy HH:mm:ss 'UTC'",System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Подтверждение существенного действия, отмена и закрытие равнозначны.</summary>
    Task<bool> ConfirmAsync(string title,string text,CancellationToken ct);
    /// <summary>Выбор реквизита перед присоединением. Да — ввод, нет — архив, null — отмена всей команды.</summary>
    async Task<bool?> ChooseValueAsync(int id,string field,string entered,string archived,bool mayTransfer,CancellationToken ct)
    {
        // Совместимость с получателями, умеющими только явно подтверждать один предложенный вариант.
        bool transfer=mayTransfer && archived.Length==0;
        var choice=transfer ? "Будет перенесено введённое значение." : "Останется значение карточки.";
        return await ConfirmAsync($"Карточка №{id}. {field}",
            $"Введено «{entered}». В карточке «{archived}». {choice}",ct) ? transfer : null;
    }

    /// <summary>Возвращает ноль для нового документа, ключ выбранной карточки либо null при отмене.</summary>
    Task<int?> ChooseSimilarAsync(ImmutableArray<SimilarCard> candidates,CancellationToken ct);
    /// <summary>Возвращает выбранного сотрудника, без неявного перехода к актору.</summary>
    Task<int?> ChooseRepresentativeAsync(ImmutableArray<SigningPerson> candidates,CancellationToken ct);
}

/// <summary>Однократный план сохранения с исходной версией целевой карточки.</summary>
public sealed record DocumentWrite<T> where T:class
{
    internal DocumentWrite(DocumentSnapshot<T> original,DocumentContent<T> input,DocumentValues values,bool saveHeader,
        SimilarKey? similarity,ImmutableArray<SimilarCard> candidates)
    {
        Original=original;
        Input=input;
        Values=values;
        SaveHeader=saveHeader;
        Similarity=similarity;
        Candidates=candidates;
    }
    /// <summary>Исходная версия с подтверждённым владельцем.</summary>
    public DocumentSnapshot<T> Original { get; }
    /// <summary>Ввод, захваченный для этой команды.</summary>
    public DocumentContent<T> Input { get; }
    /// <summary>Все физические поля, в том числе не показанные в UI.</summary>
    public DocumentValues Values { get; }
    /// <summary>Нужна запись шапки и данных, в отличие от изменения только состава.</summary>
    public bool SaveHeader { get; }
    /// <summary>Условия, по которым сверено решение о похожих карточках.</summary>
    public SimilarKey? Similarity { get; }
    /// <summary>Согласованный состав возможных целей.</summary>
    public ImmutableArray<SimilarCard> Candidates { get; }

    /// <summary>Проверяет право, версию и принадлежность в той же транзакции, что и запись.</summary>
    public DocumentContent<T> Verify(DocumentSnapshot<T> current,DocumentDefinition<T> definition)
    {
        current.Require(definition.Map.Type,Original.Id,Original.Actor);
        if (!Original.SameVersion(current) || !current.Editable || !Input.Links.Matches(current.Content.Links))
            throw new DocumentConflictException();
        Original.Content.Sections.RequireOrigin(Input.Sections);
        var binding=definition.Bind(current);
        var checkedInput=Input with
        {
            Sections=current.Content.Sections.Apply(Input.Sections),
            Links=current.Content.Links.RestoreInput(Input.Links.SaveInput())
        };
        if (!binding.Write(Input.Body,current.Values).Same(Values) || binding.Missing(checkedInput).Any() ||
            checkedInput.Links.Validate().Any(x=>x.Blocks) || definition.ValidateContent(current,checkedInput).Any(x=>x.Blocks))
            throw new DocumentRuleException("Не подтверждены реквизиты или позиции.");
        if (current.Id>0 && !current.HasForm && !current.Rights.Description &&
            Input.Header.Description!=current.Content.Header.Description)
            throw new DocumentRuleException("Нет права изменять описание карточки.");
        Input.Header.Validate(current.Type,current.Id>0?current.Content.Header:null);
        return checkedInput;
    }
}

/// <summary>Набор проверок для одной конкретной подписи или её снятия.</summary>
public sealed record SignatureWrite<T> where T:class
{
    internal SignatureWrite(DocumentSnapshot<T> original,SignatureKind kind,int employeeFor,int? removeId,FinancialEffect effect)
    {
        Original=original;
        Kind=kind;
        EmployeeFor=employeeFor;
        RemoveId=removeId;
        Effect=effect;
    }

    /// <summary>Проверенный объект и состав.</summary>
    public DocumentSnapshot<T> Original { get; }
    /// <summary>Вид подписи.</summary>
    public SignatureKind Kind { get; }
    /// <summary>Сотрудник, за которого ставится подпись.</summary>
    public int EmployeeFor { get; }
    /// <summary>Непустой ключ для команды снятия.</summary>
    public int? RemoveId { get; }
    /// <summary>Проверенные последствия снятия завершающей подписи.</summary>
    public FinancialEffect Effect { get; }

    /// <summary>Повторная проверка в транзакции, независимо от UI.</summary>
    public void Verify(DocumentSnapshot<T> current,DocumentDefinition<T> definition,FinancialEffect actual)
    {
        current.Require(definition.Map.Type,Original.Id,Original.Actor);
        if (!Original.SameVersion(current) || !current.HasForm || !current.Rights.Sign)
            throw new DocumentConflictException();
        definition.Decide(current,current.Content,Kind,EmployeeFor,RemoveId).Require();
        if (RemoveId==null && definition.VerifyContentOnSign)
        {
            var content=current.Content;
            if (definition.Bind(current).Missing(content).Any() ||
                content.Links.Validate().Any(x=>x.Blocks) ||
                content.Sections.Items.Any(section=>section.Validate().Any(x=>x.Blocks)) ||
                definition.ValidateContent(current,content).Any(x=>x.Blocks))
                throw new DocumentRuleException("Перед подписанием проверьте реквизиты и позиции документа.");
        }
        if (RemoveId is int id)
        {
            var row=current.Signs.RequireRemoval(current.Id,id);
            if (row.Fact.Kind!=Kind || row.Fact.EmployeeFor!=EmployeeFor || !Effect.Safe || !actual.Safe ||
                !Effect.Transactions.SequenceEqual(actual.Transactions))
                throw new DocumentConflictException();
        }
    }
}

/// <summary>Изменилась исходная версия, право или состав подтверждённой команды.</summary>
public sealed class DocumentConflictException() : InvalidOperationException(
    "Документ или полномочия изменились в другом окне. Проверьте изменения перед продолжением.");

/// <summary>Атомарные границы документа. Реализация сама перепроверяет сотрудника и данные при каждой операции.</summary>
public interface IDocumentStore<T> where T:class
{
    /// <summary>Проверенное чтение. Отказ не превращается в новую форму.</summary>
    Task<DocumentSnapshot<T>> ReadAsync(int id,CancellationToken ct);
    /// <summary>Проверка видимости и текущей доступности правки для индикатора присутствия.</summary>
    async Task<bool?> PresenceAsync(DocumentSnapshot<T> original,CancellationToken ct)
    {
        var current=await ReadAsync(original.Id,ct);
        return current.Actor==original.Actor && current.Type.Code==original.Type.Code && current.Id==original.Id
            ? current.Editable : null;
    }
    /// <summary>Видимые похожие документы.</summary>
    Task<ImmutableArray<SimilarCard>> FindSimilarAsync(SimilarKey key,CancellationToken ct);
    /// <summary>Ключи и значения только после успешного commit.</summary>
    Task<DocumentSnapshot<T>> WriteAsync(DocumentWrite<T> command,CancellationToken ct);
    /// <summary>Независимое изменение только описания.</summary>
    Task<DocumentSnapshot<T>> DescribeAsync(DocumentSnapshot<T> original,string description,CancellationToken ct);
    /// <summary>Есть источник подтверждения полноты. Само подтверждение необходимо получать для каждой операции.</summary>
    bool CanVerifyFinancialEffects => false;
    /// <summary>Последствия снятия завершающей подписи.</summary>
    Task<FinancialEffect> ReadEffectAsync(DocumentSnapshot<T> original,CancellationToken ct);
    /// <summary>Подтверждённое изменение одной строки подписи.</summary>
    Task<DocumentSnapshot<T>> ChangeSignatureAsync(SignatureWrite<T> command,CancellationToken ct);
    /// <summary>Только отображение результата уже подтверждённой подписи. Отправки нет.</summary>
    Task<string?> SignatureTextAsync(DocumentSnapshot<T> signed,SignatureKind kind,CancellationToken ct) =>
        Task.FromResult<string?>(null);
    /// <summary>Разрешённое удаление ЭФ без самостоятельного удаления архива.</summary>
    Task DeleteFormAsync(DocumentSnapshot<T> original,CancellationToken ct);
}

/// <summary>Проверка предметных данных и независимых связанных операций. Простым типам не нужна.</summary>
public interface IDocumentCompanion<T> where T:class
{
    /// <summary>Изменение ожидающих строк или входов.</summary>
    long Revision { get; }
    /// <summary>Остались несохранённые строки.</summary>
    bool Pending { get; }
    /// <summary>Запрещён повтор команды с неопределённым исходом.</summary>
    bool Unknown { get; }
    /// <summary>Пользователю нужно пояснить, что самостоятельная запись не отменится вместе с карточкой.</summary>
    bool IndependentChanges => false;
    /// <summary>Подтверждённые самостоятельные изменения, отдельно от ревизии локального ввода.</summary>
    long AcceptedChanges => 0;
    /// <summary>Поля дополнительного ввода для временного черновика без полномочий или результатов операций.</summary>
    string? AdditionalInput => null;
    /// <summary>При повторной авторизации проверяет видимость уже полученных независимых данных для сверки.</summary>
    Task<bool> CanRetainAsync(CancellationToken ct) => Task.FromResult(true);
    /// <summary>Показывает предложенные значения без повторной отправки и без замены данных из БД.</summary>
    IEnumerable<string> ForReview(string? input) => [];
    /// <summary>Восстановление только в проверенную область текущего экземпляра.</summary>
    Task RestoreInputAsync(string? input,CancellationToken ct) => Task.CompletedTask;
    /// <summary>Проверка целостности и доступности зависимых сведений перед основной записью.</summary>
    Task<IReadOnlyList<DocumentIssue>> CheckAsync(DocumentSnapshot<T> original,DocumentContent<T> input,CancellationToken ct);
    /// <summary>Сверка самостоятельных областей перед командой. Не выполняется при обновлении уведомлений.</summary>
    Task VerifyAsync(DocumentSnapshot<T> original,DocumentContent<T> input,DocumentIntent intent,CancellationToken ct) =>
        Task.CompletedTask;
    /// <summary>Препятствие для удаления при наличии зависимых данных.</summary>
    bool PreventDeletion => false;
    /// <summary>После подтверждения ядра, до подписи. Отказ прерывает последовательность.</summary>
    Task FlushAsync(DocumentSnapshot<T> saved,CancellationToken ct);
}
