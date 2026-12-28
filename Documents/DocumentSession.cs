using System.Collections.Immutable;
using Microsoft.Data.SqlClient;

namespace Clayzor.Lib.Entities.Documents;

/// <summary>Один владелец изменений, согласий и последовательности команд одной открытой формы.</summary>
public sealed class DocumentSession<T> where T:class
{
    private readonly IDocumentStore<T> _store;
    private readonly DocumentDefinition<T> _definition;
    private readonly IDocumentCompanion<T>? _related;
    private long _revision;
    private int _busy;
    private bool _unknown;
    private readonly Dictionary<string,string> _raw=[];
    private string? _descriptionEdit;

    /// <summary>Проверяет тип и владельца до появления рабочего редактора.</summary>
    public DocumentSession(DocumentDefinition<T> definition,IDocumentStore<T> store,DocumentSnapshot<T> source,
        int expectedId,int actor,bool print=false,IDocumentCompanion<T>? related=null)
    {
        source.Require(definition.Map.Type,expectedId,actor);
        _definition=definition;
        _store=store;
        _related=related;
        Fields=definition.Bind(source);
        Source=source;
        Input=source.Content;
        Print=print;
        if (print && !source.HasForm) throw new DocumentRuleException("Электронная форма для печати не найдена.");
    }

    /// <summary>Связанная область текущего экземпляра.</summary>
    public IDocumentCompanion<T>? Companion => _related;

    /// <summary>Проверенная карта реквизитов.</summary>
    public BoundDocumentMap<T> Fields { get; private set; }
    /// <summary>Исходный снимок или последняя подтверждённая запись.</summary>
    public DocumentSnapshot<T> Source { get; private set; }
    /// <summary>Изменения только данного редактора.</summary>
    public DocumentContent<T> Input { get; private set; }
    /// <summary>Непринятые значения контролов.</summary>
    public IReadOnlyDictionary<string,string> Raw => _raw;
    /// <summary>Режим без изменяющих команд и черновика.</summary>
    public bool Print { get; }
    /// <summary>Ревизия, включая связанные правки и непринятый ввод.</summary>
    public long Revision => _revision + (_related?.Revision??0);
    /// <summary>Ожидание решения, чтения или выполнения.</summary>
    public bool Busy => Volatile.Read(ref _busy)!=0;
    /// <summary>Выяснение результата возможно только независимой сверкой.</summary>
    public bool Unknown => _unknown || _related?.Unknown==true;
    /// <summary>Перезапись более свежего содержимого запрещена.</summary>
    public bool Conflict { get; private set; }
    /// <summary>Есть ошибки последующего чтения.</summary>
    public bool NeedsRead { get; private set; }
    /// <summary>Самостоятельный редактор описания при заблокированном теле.</summary>
    public string? DescriptionEdit => _descriptionEdit;
    /// <summary>Изменение шапки или тела независимо от порядка секций.</summary>
    public bool BodyChanged => Input.Header!=Source.Content.Header || !EqualityComparer<T>.Default.Equals(Input.Body,Source.Content.Body);
    /// <summary>Включает изменение одной ячейки или ссылки.</summary>
    public bool CoreChanged => BodyChanged || Input.Links.Modified || Input.Sections.Modified;
    /// <summary>Есть ожидающие действия в другой базе.</summary>
    public bool Pending => _related?.Pending==true;
    /// <summary>Данные требуют решения при отмене.</summary>
    public bool Modified => CoreChanged || Pending || _raw.Count>0 ||
        _descriptionEdit!=null && _descriptionEdit!=Source.Content.Header.Description;
    /// <summary>Запрет на запись из текущего состояния.</summary>
    public bool Blocked => Print || Unknown || Conflict || NeedsRead || Deleted;
    /// <summary>Контракт последствий удаления должен быть доказан на снимке хранилищем.</summary>
    public bool CanDelete => !Blocked && !Modified && _descriptionEdit==null && Source.HasForm &&
        Source.Rights.Delete && _related?.PreventDeletion!=true && !Source.Signs.Signed && Source.Archive.ImagesComplete &&
        !string.IsNullOrWhiteSpace(Source.Archive.VerifiedDeletionEffect);
    /// <summary>Форма удалена штатной командой.</summary>
    public bool Deleted { get; private set; }
    /// <summary>Доступность ввода полей. Допуск повторно проверяется исполнителем.</summary>
    public bool Editable => !Blocked && Source.Editable && _descriptionEdit==null;
    /// <summary>Отдельные проверки полей и уведомления бизнес-правил.</summary>
    public ImmutableArray<DocumentIssue> Issues { get; private set; } = [];

    /// <summary>Регистрирует изменение полей как одну ревизию, включая зависимые вычисления.</summary>
    public void Change(DocumentContent<T> value)
    {
        if (!Editable) throw new DocumentRuleException("Редактирование недоступно.");
        if (Input==value) return;
        if (Busy && (Input.Links!=value.Links || Input.Sections!=value.Sections))
            throw new DocumentRuleException("Дождитесь сохранения строк и связей.");
        Input=value;
        Issues=[];
        _revision++;
    }

    /// <summary>Меняет только состояние непринятого ввода. Null означает подтверждённое значение.</summary>
    public void SetRaw(string path,string? text)
    {
        if (!Editable) return;
        if (text==null ? !_raw.Remove(path) : _raw.TryGetValue(path,out var old) && old==text) return;
        if (text!=null) _raw[path]=text;
        Issues=[];
        _revision++;
    }

    /// <summary>Разрешённый независимый редактор. Null отменяет ввод.</summary>
    public void EditDescription(string? text)
    {
        if (Blocked || Source.Editable || !Source.HasForm || !Source.Rights.Description)
            throw new DocumentRuleException("Нет права изменять описание.");
        if (text==_descriptionEdit) return;
        _descriptionEdit=text;
        _revision++;
    }

    /// <summary>Сигнал извне не переносит значения полей или авторизацию.</summary>
    public void SetConflict() { Conflict=true; _revision++; }
    /// <summary>После подтверждённой записи доступно только повторное чтение.</summary>
    public void ReadFailed() => NeedsRead=true;

    /// <summary>Обновление при изменениях не подменяет значения из источника.</summary>
    public async Task ValidateAsync(CancellationToken ct,bool notificationsOnly=false)
    {
        var input=Input;
        var revision=Revision;
        List<DocumentIssue> result=[.._raw.Keys.Select(x=>new DocumentIssue(x,"Завершите ввод значения."))];
        foreach (var id in Fields.Missing(input.Body))
            result.Add(new(id.ToString(),"Обязательное поле."));
        if (input.Header.Description.Length>500 || _descriptionEdit?.Length>500)
            result.Add(new("description","Допускается не более 500 символов."));
        result.AddRange(input.Links.Validate());
        result.AddRange(input.Sections.Items.SelectMany(x=>x.Validate()));
        if (_definition.Check!=null) result.AddRange(_definition.Check(input));
        if (_related!=null) result.AddRange(await _related.CheckAsync(Source,input,ct));
        if (revision==Revision && !ct.IsCancellationRequested)
            Issues=notificationsOnly ? [..result.Where(x=>!x.Blocks)] : [..result];
    }

    /// <summary>Исполняет намерение один раз. После каждого ожидания проверяются ревизия и цель.</summary>
    public async Task<DocumentResult> ExecuteAsync(DocumentIntent intent,IDocumentQuestions questions,
        CancellationToken ct=default,int? signatureId=null,Func<int,Task>? keyAccepted=null)
    {
        if (Blocked || Interlocked.CompareExchange(ref _busy,1,0)!=0)
            return new(Unknown?DocumentOutcome.Unknown:DocumentOutcome.Refused,Source.Id,"Команда недоступна.");
        bool core=false, signed=false, writing=false, changedTarget=false;
        var rev=Revision;
        bool Current() => !ct.IsCancellationRequested && rev==Revision && !Blocked;
        DocumentResult Result(DocumentOutcome state,string? reason=null,Exception? failure=null) =>
            new(core && state is DocumentOutcome.Cancelled or DocumentOutcome.Refused ? DocumentOutcome.Partial : state,
                Source.Id,reason,core,signed,failure);
        void Adopt(DocumentSnapshot<T> saved,DocumentContent<T> submitted)
        {
            var late=Input;
            Fields=_definition.Bind(saved);
            Source=saved;
            Input=saved.Content with
            {
                Body=EqualityComparer<T>.Default.Equals(late.Body,submitted.Body) ? saved.Content.Body : late.Body,
                Header=late.Header==submitted.Header ? saved.Content.Header : late.Header with
                {
                    Number=late.Header.Number==submitted.Header.Number ? saved.Content.Header.Number : late.Header.Number,
                    Choice=late.Header.Number==submitted.Header.Number && late.Header.Choice==submitted.Header.Choice ?
                        saved.Content.Header.Choice : late.Header.Choice
                },
                Links=late.Links==submitted.Links ? saved.Content.Links : late.Links,
                Sections=late.Sections==submitted.Sections ? saved.Content.Sections : late.Sections
            };
        }
        try
        {
            if (!Enum.IsDefined(intent)) throw new DocumentRuleException("Неизвестная команда.");
            var original=Source;
            var input=Input;
            var id=original.Id;
            if (intent==DocumentIntent.Description)
            {
                var text=_descriptionEdit;
                if (text==null || !original.HasForm || !original.Rights.Description || text.Length>500 || CoreChanged || Pending)
                    throw new DocumentRuleException("Проверьте доступ и длину описания.");
                if (text==original.Content.Header.Description) return Result(DocumentOutcome.Unchanged);
                writing=true;
                var described=await _store.DescribeAsync(original,text,ct);
                writing=false;
                Adopt(described,input);
                if (rev==Revision) _descriptionEdit=null;
                core=true;
                return Result(DocumentOutcome.Accepted);
            }
            if (_descriptionEdit!=null) throw new DocumentRuleException("Завершите изменение описания.");
            if (intent==DocumentIntent.DeleteForm)
            {
                if (!CanDelete)
                    throw new DocumentRuleException("Удаление недоступно. Последствия для карточки и изображений не подтверждены.");
                if (!await questions.ConfirmAsync("Удаление электронной формы",
                    $"Документ №{id}. {original.Archive.VerifiedDeletionEffect}",ct) || !Current())
                    return Result(DocumentOutcome.Cancelled);
                if (_related!=null) await _related.VerifyAsync(original,input,intent,ct);
                if (!Current()) return Result(DocumentOutcome.Cancelled);
                writing=true;
                await _store.DeleteFormAsync(original,ct);
                writing=false;
                Deleted=true;
                core=true;
                return Result(DocumentOutcome.Accepted);
            }
            if (intent==DocumentIntent.Revoke)
            {
                if (Modified || !original.Rights.Sign || !original.HasForm || signatureId is not >0)
                    throw new DocumentRuleException("Снятие подписи недоступно.");
                var row=original.Signs.RequireRemoval(id,signatureId.Value);
                var fact=row.Fact;
                var effect=fact.Kind==SignatureKind.Final ? await _store.ReadEffectAsync(original,ct) : FinancialEffect.None;
                if (!effect.Safe) throw new DocumentRuleException("Снятие заблокировано до проверки финансовых последствий.");
                if (!Current()) return Result(DocumentOutcome.Cancelled);
                if (fact.Actor!=original.Actor && fact.EmployeeFor!=original.Actor &&
                    !await questions.ConfirmAsync("Снять чужую подпись?",$"{row.ForName}, подписал {row.ActorName}. Документ №{id}.",ct))
                    return Result(DocumentOutcome.Cancelled);
                if (!Current() || !effect.Transactions.IsEmpty && !await questions.ConfirmAsync("Финансовые последствия",
                    $"Снятие подписи затронет операций — {effect.Transactions.Length}. Продолжить?",ct) || !Current())
                    return Result(DocumentOutcome.Cancelled);
                writing=true;
                var unsigned=await _store.ChangeSignatureAsync(new(original,fact.Kind,fact.EmployeeFor,fact.Id,effect),ct);
                writing=false;
                Adopt(unsigned,input);
                signed=true;
                return Result(DocumentOutcome.Accepted);
            }

            var signing=intent is DocumentIntent.Sign or DocumentIntent.Finish;
            var kind=intent==DocumentIntent.Finish ? SignatureKind.Final : SignatureKind.Ordinary;
            var attach=id>0 && !original.HasForm;
            if (attach && intent!=DocumentIntent.Attach || !attach && intent==DocumentIntent.Attach)
                throw new DocumentRuleException("Для карточки без данных требуется отдельное добавление ЭФ.");
            if (!signing && !Modified && !attach) return Result(DocumentOutcome.Unchanged);
            if ((CoreChanged || !original.HasForm) && !original.Editable)
                throw new DocumentRuleException("Изменение документа недоступно.");
            if (signing && original.HasForm && (!original.Rights.Sign || !original.Signs.Allows(kind)))
                throw new DocumentRuleException("Нет допуска к подписи.");
            await ValidateAsync(ct);
            if (!Current()) return Result(DocumentOutcome.Cancelled,"Ввод изменился. Проверьте данные.");
            if (Issues.Any(x=>x.Blocks)) return Result(DocumentOutcome.Refused,Issues.First(x=>x.Blocks).Message);
            if (_related!=null) await _related.VerifyAsync(original,input,intent,ct);
            if (!Current()) return Result(DocumentOutcome.Cancelled);
            if (signing && _definition.RestrictSign?.Invoke(input,kind) is { } restriction)
                return Result(DocumentOutcome.Refused,restriction);
            if (signing && (Modified || !original.HasForm) && !await questions.ConfirmAsync("Сохранить перед подписью?",
                "Сначала будут сохранены документ и связанные строки. При отказе подписи они останутся в базе.",ct))
                return Result(DocumentOutcome.Cancelled);

            if (CoreChanged || !original.HasForm)
            {
                if (!Current()) return Result(DocumentOutcome.Cancelled);
                var plan=await PrepareAsync(original,input,questions,ct);
                if (plan==null || !Current()) return Result(DocumentOutcome.Cancelled);
                changedTarget=plan.Original.Id!=id;
                if (_related!=null)
                {
                    await _related.VerifyAsync(plan.Original,plan.Input,intent,ct);
                    if (!Current()) return Result(DocumentOutcome.Cancelled);
                    var issues=await _related.CheckAsync(plan.Original,plan.Input,ct);
                    if (!Current()) return Result(DocumentOutcome.Cancelled);
                    if (issues.FirstOrDefault(x=>x.Blocks) is {} problem) throw new DocumentRuleException(problem.Message);
                }
                writing=true;
                var saved=await _store.WriteAsync(plan,ct);
                writing=false;
                core=true;
                Adopt(saved,input);
                // DS_doc уже зафиксирован. Перенос идентичности должен предшествовать любой отдельной фазе.
                if (saved.Id!=id && keyAccepted!=null)
                {
                    try { await keyAccepted(saved.Id); }
                    catch (Exception ex)
                    {
                        return Result(DocumentOutcome.Partial,"Документ сохранён. Не удалось перенести форму на постоянный адрес.",ex);
                    }
                }
                if (!Current()) return Result(DocumentOutcome.Partial,"Документ сохранён. Проверьте более поздние изменения.");
            }
            if (Pending)
            {
                if (!Current() || _related==null) return Result(DocumentOutcome.Cancelled);
                var previous=Input;
                await _related.FlushAsync(Source,ct);
                if (Pending || Unknown || previous!=Input || _raw.Count>0 || !Current())
                    return Result(Unknown ? DocumentOutcome.Unknown : DocumentOutcome.Partial,"Проверьте статус связанных записей.");
            }
            if (!signing) return Result(DocumentOutcome.Accepted);
            if (!Current() || Modified) return Result(DocumentOutcome.Partial,"Проверьте изменения перед подписью.");
            var signer=Source;
            if (!signer.HasForm || !signer.Rights.Sign || !signer.Signs.Allows(kind))
                throw new DocumentRuleException("Для сохранённой формы подпись недоступна.");
            var choices=signer.Signs.Representatives;
            int? selected=choices.Length==1 && choices[0].Id==signer.Actor ? signer.Actor :
                await questions.ChooseRepresentativeAsync(choices,ct);
            if (selected==null || !Current()) return Result(DocumentOutcome.Cancelled);
            var representative=choices.SingleOrDefault(x=>x.Id==selected)
                ?? throw new DocumentRuleException("Не подтверждено представительство.");
            if (kind==SignatureKind.Final || changedTarget)
            {
                var title=kind==SignatureKind.Final ? "Завершить документ?" : "Подтвердите документ";
                if (!await questions.ConfirmAsync(title,$"Документ №{signer.Id}. За кого — {representative.Name}. " +
                    (kind==SignatureKind.Final ? "Другие подписи после завершения недоступны." : "Подписать выбранную форму?"),ct))
                    return Result(DocumentOutcome.Cancelled);
            }
            if (!Current() || Pending || Modified) return Result(DocumentOutcome.Cancelled);
            if (_related!=null)
            {
                await _related.VerifyAsync(signer,Input,intent,ct);
                if (!Current()) return Result(DocumentOutcome.Cancelled);
                var issues=await _related.CheckAsync(signer,Input,ct);
                if (!Current() || Modified) return Result(DocumentOutcome.Cancelled);
                if (issues.FirstOrDefault(x=>x.Blocks) is {} problem) throw new DocumentRuleException(problem.Message);
            }
            writing=true;
            var updated=await _store.ChangeSignatureAsync(new(signer,kind,selected.Value,null,FinancialEffect.None),ct);
            writing=false;
            Adopt(updated,signer.Content);
            signed=true;
            if (rev!=Revision || Modified)
            {
                SetConflict();
                return Result(DocumentOutcome.Partial,"Подписана предыдущая версия. Поздний ввод сохранён отдельно.");
            }
            try
            {
                var message=await _store.SignatureTextAsync(updated,kind,ct);
                return Result(DocumentOutcome.Accepted,string.IsNullOrWhiteSpace(message)?null:message);
            }
            catch (Exception ex)
            {
                return Result(DocumentOutcome.Accepted,"Подпись добавлена. Не удалось прочитать текст подтверждения.",ex);
            }
        }
        catch (DocumentConflictException error)
        {
            SetConflict();
            return Result(DocumentOutcome.Conflict,error.Message,error);
        }
        catch (DocumentRuleException error)
        {
            return Result(Pending && Source.Id>0 ? DocumentOutcome.Partial : DocumentOutcome.Refused,error.Message,error);
        }
        catch (Exception error)
        {
            _unknown=error is DocumentWriteException write ? write.Uncertain :
                writing && error is not SqlException { Number:229 or 230 };
            if (Unknown) return Result(DocumentOutcome.Unknown,"Результат операции неизвестен. Повтор записи заблокирован.",error);
            return Result(Pending && Source.Id>0 ? DocumentOutcome.Partial : DocumentOutcome.Refused,
                error is OperationCanceledException ? "Действие прервано." : "Операция не выполнена.",error);
        }
        finally { Volatile.Write(ref _busy,0); }
    }

    private async Task<DocumentWrite<T>?> PrepareAsync(DocumentSnapshot<T> source,DocumentContent<T> input,
        IDocumentQuestions questions,CancellationToken ct)
    {
        var target=source;
        var header=input.Header;
        header.Validate(source.Type,source.Id>0?source.Content.Header:null);
        var values=Fields.Write(input.Body,source.Values);
        var key=SimilarKey.From(source,header,values);
        var original=SimilarKey.From(source,source.Content.Header,source.Values);
        var check=!source.HasForm || original!=key;
        ImmutableArray<SimilarCard> candidates=[];
        if (header.Choice==NumberChoice.Text && (source.Id==0 || header.Number!=source.Content.Header.Number) &&
            !await questions.ConfirmAsync("Номер документа",$"Оставить введённый номер «{header.Number}»?",ct)) return null;
        if (check)
        {
            candidates=await _store.FindSimilarAsync(key,ct);
            if (candidates.Length>0)
            {
                var choice=await questions.ChooseSimilarAsync(source.Id==0 ? candidates :
                    [..candidates.Select(x=>x with { CanAttach=false })],ct);
                if (!choice.HasValue) return null;
                if (choice.Value!=0)
                {
                    var selected=candidates.SingleOrDefault(x=>x.Id==choice && x.CanAttach);
                    if (source.Id!=0 || selected==null || input.Links.Modified || input.Sections.Modified)
                        throw new DocumentRuleException("Недопустимая смена карточки.");
                    target=await _store.ReadAsync(choice.Value,ct);
                    target.Require(source.Type.Code,choice.Value,source.Actor);
                    if (!target.CanAttach || !source.Type.Same(target.Type) || target.Audit.HeaderUtc!=selected.Version)
                        throw new DocumentConflictException();
                    if (!await questions.ConfirmAsync("Добавить электронную форму?",
                        $"Карточка №{target.Id}. {selected.Caption}",ct)) return null;
                    input=input with { Links=target.Content.Links, Sections=target.Content.Sections,
                        Header=target.Content.Header with { Description=target.Content.Header.Description.Length==0
                            ? header.Description : target.Content.Header.Description } };
                    values=Fields.Write(input.Body,target.Values);
                }
            }
        }
        return new(target,input,values,!target.HasForm || BodyChanged,check?key:null,candidates);
    }
}
