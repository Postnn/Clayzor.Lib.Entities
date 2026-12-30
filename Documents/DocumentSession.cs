using System.Collections.Immutable;

namespace Clayzor.Lib.Entities.Documents;

/// <summary>Один владелец изменений, согласий и последовательности команд одной открытой формы.</summary>
public sealed partial class DocumentSession<T> where T:class
{
    private readonly IDocumentStore<T> _store;
    private readonly DocumentDefinition<T> _definition;
    private readonly IDocumentCompanion<T>? _related;
    private long _revision;
    private int _busy;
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
    public bool Unknown => _uncertain!=null || _related?.Unknown==true;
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
    public bool Blocked => Print || Unknown || Conflict || NeedsRead || Deleted || Revoked;
    /// <summary>До повторного открытия нет разрешения ни на одну команду старой модели.</summary>
    public bool Revoked { get; private set; }

    /// <summary>Окончательно закрывает текущую сессию для действий, включая запоздалый ввод.</summary>
    public void RevokeAccess()
    {
        Revoked=true;
        ProtectInputAsync=null;
        _revision++;
    }
    /// <summary>Контракт последствий удаления должен быть доказан на снимке хранилищем.</summary>
    public bool CanDelete => !ViewOnly && !Blocked && !Modified && _descriptionEdit==null && Source.HasForm &&
        Source.Rights.Delete && _related?.PreventDeletion!=true && !Source.Signs.Signed && Source.Archive.ImagesComplete &&
        !string.IsNullOrWhiteSpace(Source.Archive.VerifiedDeletionEffect);
    /// <summary>Форма удалена штатной командой.</summary>
    public bool Deleted { get; private set; }
    /// <summary>Доступность ввода полей. Допуск повторно проверяется исполнителем.</summary>
    public bool Editable => !ViewOnly && !Blocked && Source.Editable && _descriptionEdit==null;
    /// <summary>Запрет изменения данных для этого открытия. Не подменяет версию прав сотрудника.</summary>
    public bool ViewOnly { get; init; }
    /// <summary>Подтверждение последствий конкретной ЭФ после выбора целевой карточки и до начала транзакции.</summary>
    public Func<DocumentSnapshot<T>,DocumentContent<T>,IDocumentQuestions,CancellationToken,Task<bool>>? ConfirmWriteAsync { get; init; }
    /// <summary>Запрет операций над подписями для этого открытия.</summary>
    public bool SuppressSignatures { get; init; }
    /// <summary>Отдельные проверки полей и уведомления бизнес-правил.</summary>
    public ImmutableArray<DocumentIssue> Issues { get; private set; } = [];

    /// <summary>Одинаковая политика типа при построении команды, согласии и исполнении.</summary>
    public SignatureDecision Signature(SignatureKind kind,int? employeeFor=null,int? removeId=null)
    {
        if (SuppressSignatures || ViewOnly && !Source.HasForm)
            return SignatureDecision.Denied("В этом режиме подпись недоступна.");
        var decision=_definition.Decide(Source,Input,kind,employeeFor,removeId);
        if (decision.Allowed && removeId.HasValue && kind==SignatureKind.Final && !_store.CanVerifyFinancialEffects)
            return SignatureDecision.Denied("Невозможно подтвердить полноту сведений о финансовых последствиях.");
        return decision;
    }

    /// <summary>Регистрирует изменение полей как одну ревизию, включая зависимые вычисления.</summary>
    public void Change(DocumentContent<T> value)
    {
        if (!Editable) throw new DocumentRuleException("Редактирование недоступно.");
        if (Input==value) return;
        if (Busy && (Input.Links!=value.Links || Input.Sections!=value.Sections))
            throw new DocumentRuleException("Дождитесь сохранения строк и связей.");
        Source.Content.Sections.RequireOrigin(value.Sections);
        if (!value.Links.Matches(Source.Content.Links)) throw new DocumentRuleException("Изменился источник связей.");
        if (Input.Sections!=value.Sections)
            foreach (var path in _raw.Keys.Where(IsCell).Where(x=>!value.Sections.OwnsCell(x)).ToArray()) _raw.Remove(path);
        Input=value;
        KeepCellIssues();
        _revision++;
    }

    // Обновление одной ячейки не скрывает ещё не исправленные ошибки соседних.
    private void KeepCellIssues() => Issues=[..Issues.Where(x=>IsCell(x.Path) && _raw.ContainsKey(x.Path))];

    private static bool IsCell(string path) => path.StartsWith("cell/",StringComparison.Ordinal);

    /// <summary>Меняет только состояние непринятого ввода. Null означает подтверждённое значение.</summary>
    public void SetRaw(string path,string? text)
    {
        if (!Editable) return;
        if (IsCell(path) && !Input.Sections.OwnsCell(path)) throw new DocumentConflictException();
        if (text==null ? !_raw.Remove(path) : _raw.TryGetValue(path,out var old) && old==text) return;
        if (text!=null) _raw[path]=text;
        KeepCellIssues();
        _revision++;
    }

    /// <summary>Разрешённый независимый редактор. Null отменяет ввод.</summary>
    public void EditDescription(string? text)
    {
        if (ViewOnly || Blocked || Source.Editable || !Source.HasForm || !Source.Rights.Description)
            throw new DocumentRuleException("Нет права изменять описание.");
        if (text==_descriptionEdit) return;
        _descriptionEdit=text;
        _revision++;
    }

    /// <summary>Сигнал извне не переносит значения полей или авторизацию.</summary>
    public void SetConflict()
    {
        if (Conflict) return;
        Conflict=true;
        _revision++;
    }
    /// <summary>После подтверждённой записи доступно только повторное чтение.</summary>
    public void ReadFailed() => NeedsRead=true;

    /// <summary>Обновление при изменениях не подменяет значения из источника.</summary>
    public async Task ValidateAsync(CancellationToken ct,bool notificationsOnly=false)
    {
        var input=Input;
        var revision=Revision;
        List<DocumentIssue> result=[.._raw.Keys.Select(x=>new DocumentIssue(x,"Завершите ввод значения."))];
        foreach (var id in Fields.Missing(input))
            result.Add(new(id.ToString(),"Обязательное поле."));
        if (input.Header.Description.Length>500 || _descriptionEdit?.Length>500)
            result.Add(new("description","Допускается не более 500 символов."));
        result.AddRange(input.Links.Validate());
        result.AddRange(input.Sections.Items.SelectMany(x=>x.Validate()));
        result.AddRange(_definition.ValidateContent(Source,input));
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
        bool core=false, signed=false, changedTarget=false;
        var signing=intent is DocumentIntent.Sign or DocumentIntent.Finish;
        var rev=Revision;
        bool Current() => !ct.IsCancellationRequested && rev==Revision && !Blocked;
        DocumentResult Result(DocumentOutcome state,string? reason=null,Exception? failure=null)
        {
            if (state==DocumentOutcome.Unknown && _uncertain!=null) reason=_uncertain.Message;
            else if (core && signing && !signed)
                reason=$"Документ №{Source.Id} сохранён. Подпись не добавлена."+(string.IsNullOrEmpty(reason)?"":" "+reason);
            return new(core && state is DocumentOutcome.Cancelled or DocumentOutcome.Refused ? DocumentOutcome.Partial : state,
                Source.Id,reason,core,signed,failure);
        }

        void Adopt(DocumentSnapshot<T> saved,DocumentContent<T> submitted)
        {
            var late=Input;
            foreach (var path in _raw.Keys.Where(IsCell).ToArray())
            {
                var next=late.Sections.TransferCell(path,saved.Content.Sections);
                if (next==null) { SetConflict(); continue; }
                if (_raw.Remove(path,out var text)) _raw[next]=text;
            }
            Fields=_definition.Bind(saved);
            Source=saved;
            Input=saved.Content with
            {
                Body=EqualityComparer<T>.Default.Equals(late.Body,submitted.Body) ? saved.Content.Body : late.Body,
                Header=late.Header==submitted.Header ? saved.Content.Header : late.Header with
                {
                    Date=late.Header.Date==submitted.Header.Date ? saved.Content.Header.Date : late.Header.Date,
                    Name=late.Header.Name==submitted.Header.Name ? saved.Content.Header.Name : late.Header.Name,
                    Description=late.Header.Description==submitted.Header.Description ? saved.Content.Header.Description : late.Header.Description,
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
            if (ViewOnly && (!(signing || intent==DocumentIntent.Revoke) || Modified || !Source.HasForm))
                throw new DocumentRuleException("Документ открыт для просмотра.");
            var original=Source;
            var input=Input;
            var id=original.Id;
            if (intent==DocumentIntent.Description)
            {
                var text=_descriptionEdit;
                if (text==null || !original.HasForm || !original.Rights.Description || text.Length>500 || CoreChanged || Pending)
                    throw new DocumentRuleException("Проверьте доступ и длину описания.");
                if (text==original.Content.Header.Description) return Result(DocumentOutcome.Unchanged);
                var described=await SendAsync(new(DocumentPhase.Description,id),
                    ()=>_store.DescribeAsync(original,text,ct),ct);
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
                await SendAsync(new(DocumentPhase.Deletion,id),async ()=>
                {
                    await _store.DeleteFormAsync(original,ct);
                    return true;
                },ct);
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
                Signature(fact.Kind,fact.EmployeeFor,fact.Id).Require();
                var effect=fact.Kind==SignatureKind.Final ? await _store.ReadEffectAsync(original,ct) : FinancialEffect.None;
                if (!effect.Safe) throw new DocumentRuleException("Снятие заблокировано до проверки финансовых последствий.");
                if (!Current()) return Result(DocumentOutcome.Cancelled);
                if (fact.Actor!=original.Actor && fact.EmployeeFor!=original.Actor &&
                    !await questions.ConfirmAsync("Снять чужую подпись?",row.Confirmation(questions.EventTime(fact.AtUtc)),ct))
                    return Result(DocumentOutcome.Cancelled);
                if (!Current() || !effect.Transactions.IsEmpty && !await questions.ConfirmAsync("Финансовые последствия",
                    $"Снятие подписи затронет операций — {effect.Transactions.Length}. Продолжить?",ct) || !Current())
                    return Result(DocumentOutcome.Cancelled);
                var unsigned=await SendAsync(new(DocumentPhase.Revocation,id,RowId:fact.Id,EmployeeFor:fact.EmployeeFor,Kind:fact.Kind),
                    ()=>_store.ChangeSignatureAsync(new(original,fact.Kind,fact.EmployeeFor,fact.Id,effect),ct),ct);
                Adopt(unsigned,input);
                signed=true;
                return Result(DocumentOutcome.Accepted);
            }

            var kind=intent==DocumentIntent.Finish ? SignatureKind.Final : SignatureKind.Ordinary;
            var attach=id>0 && !original.HasForm;
            if (attach && intent!=DocumentIntent.Attach || !attach && intent==DocumentIntent.Attach)
                throw new DocumentRuleException("Для карточки без данных требуется отдельное добавление ЭФ.");
            if (!signing && !Modified && !attach) return Result(DocumentOutcome.Unchanged);
            if ((CoreChanged || !original.HasForm) && !original.Editable)
                throw new DocumentRuleException("Изменение документа недоступно.");
            if (signing) Signature(kind).Require();
            await ValidateAsync(ct);
            if (!Current()) return Result(DocumentOutcome.Cancelled,"Ввод изменился. Проверьте данные.");
            if (Issues.Any(x=>x.Blocks)) return Result(DocumentOutcome.Refused,Issues.First(x=>x.Blocks).Message);
            if (_related!=null) await _related.VerifyAsync(original,input,intent,ct);
            if (!Current()) return Result(DocumentOutcome.Cancelled);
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
                if(ConfirmWriteAsync!=null && (!await ConfirmWriteAsync(plan.Original,plan.Input,questions,ct) || !Current()))
                    return Result(DocumentOutcome.Cancelled);
                var saved=await SendAsync(new(DocumentPhase.Document,plan.Original.Id),()=>_store.WriteAsync(plan,ct),ct);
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
            var decision=Signature(kind);
            decision.Require();
            var choices=decision.Candidates;
            int? selected=decision.Choose ? await questions.ChooseRepresentativeAsync(choices,ct) : signer.Actor;
            if (selected==null || !Current()) return Result(DocumentOutcome.Cancelled);
            Signature(kind,selected.Value).Require();
            var representative=choices.SingleOrDefault(x=>x.Id==selected)
                ?? throw new DocumentRuleException("Не подтверждено представительство.");
            if (kind==SignatureKind.Final || changedTarget)
            {
                var title=kind==SignatureKind.Final ? "Завершить документ?" : "Подтвердите документ";
                if (!await questions.ConfirmAsync(title,$"Документ №{signer.Id}. За кого — {representative.Name} (№{representative.Id}). " +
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
            var updated=await SendAsync(new(DocumentPhase.Signing,signer.Id,EmployeeFor:selected.Value,Kind:kind),
                ()=>_store.ChangeSignatureAsync(new(signer,kind,selected.Value,null,FinancialEffect.None),ct),ct);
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
            if (error.Revokes(Source.Id)) RevokeAccess();
            return Result(Pending && Source.Id>0 ? DocumentOutcome.Partial : DocumentOutcome.Refused,error.Message,error);
        }
        catch (Exception error)
        {
            if (Unknown) return Result(DocumentOutcome.Unknown,"Результат операции неизвестен. Повтор записи заблокирован.",error);
            return Result(Pending && Source.Id>0 ? DocumentOutcome.Partial : DocumentOutcome.Refused,
                error is OperationCanceledException ? "Действие прервано." : "Операция не выполнена.",error);
        }
        finally { Volatile.Write(ref _busy,0); }
    }

    // Показываем результат по перечитанной карточке, независимо от краткой подписи кандидата.
    private static string NumberOnAttachment(DocumentHeader input,DocumentHeader archive)
    {
        var result=archive.Choice switch
        {
            NumberChoice.Text=>$"«{archive.Number}»",
            NumberChoice.Generate=>"назначается автоматически",
            _=>"без номера"
        };
        var difference=(input.Number,input.Choice)==(archive.Number,archive.Choice) ? "" : input.Choice switch
        {
            NumberChoice.Text=>$"Введённый номер «{input.Number}» не переносится. ",
            NumberChoice.Generate=>"Новый номер не запрашивается. ",
            _=>"При вводе выбран вариант «без номера». "
        };
        return $"{difference}Номер после присоединения — {result}.";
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
                var transfer=source.Id==0 && !input.Links.Modified && !input.Sections.Modified;
                var choice=await questions.ChooseSimilarAsync(transfer ? candidates :
                    [..candidates.Select(x=>x with { CanAttach=false })],ct);
                if (!choice.HasValue) return null;
                if (choice.Value!=0)
                {
                    var selected=candidates.SingleOrDefault(x=>x.Id==choice && x.CanAttach);
                    if (!transfer || selected==null)
                        throw new DocumentRuleException("Недопустимая смена карточки.");
                    target=await _store.ReadAsync(choice.Value,ct);
                    target.Require(source.Type.Code,choice.Value,source.Actor);
                    if (!target.CanAttach || !source.Type.Same(target.Type) || target.Audit.HeaderUtc!=selected.Version)
                        throw new DocumentConflictException();
                    var existing=target.Content.Header;
                    var merged=existing;
                    if (header.Description!=existing.Description)
                    {
                        var use=await questions.ChooseValueAsync(target.Id,"Описание документа в архиве",
                            header.Description,existing.Description,target.Rights.Description,ct);
                        if (!use.HasValue) return null;
                        if (use.Value && !target.Rights.Description) throw new DocumentRuleException("Изменить описание нельзя.");
                        if (use.Value) merged=merged with { Description=header.Description };
                    }
                    if (target.Type.HasName && header.Name!=existing.Name)
                    {
                        var use=await questions.ChooseValueAsync(target.Id,"Название документа",header.Name,existing.Name,true,ct);
                        if (!use.HasValue) return null;
                        if (use.Value) merged=merged with { Name=header.Name };
                    }
                    if (header.Date!=existing.Date)
                    {
                        var use=await questions.ChooseValueAsync(target.Id,"Дата документа",header.Date.ToString("dd.MM.yyyy"),
                            existing.Date.ToString("dd.MM.yyyy"),!target.Type.AutoDate,ct);
                        if (!use.HasValue) return null;
                        if (use.Value && target.Type.AutoDate) throw new DocumentRuleException("Изменить дату нельзя.");
                        if (use.Value) merged=merged with { Date=header.Date };
                    }
                    if (!await questions.ConfirmAsync("Добавить электронную форму?",
                        $"Карточка №{target.Id}. {selected.Caption}. {NumberOnAttachment(header,existing)}",ct)) return null;
                    input=input with { Links=target.Content.Links, Sections=target.Content.Sections, Header=merged };
                    values=Fields.Write(input.Body,target.Values);
                }
            }
        }
        return new(target,input,values,!target.HasForm || BodyChanged,check?key:null,candidates);
    }
}
