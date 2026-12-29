using Clayzor.Lib.Entities.Inventory;

namespace Clayzor.Lib.Entities.Documents.Vacation;

/// <summary>Создаёт новый контекст при каждом переходе. Не держит состояние отдельной вкладки в DI.</summary>
public sealed class VacationEditors(DocumentDefinition<VacationBody> definition,IDocumentStore<VacationBody> archive,
    IDocumentActor actor,IVacationDirectory directory,IVacationCalendar calendar,IVacationReplacements replacements,TimeProvider clock)
{
    /// <summary>Сначала читает доступную цель целиком, затем публикует готовую модель потребителю.</summary>
    public async Task<VacationEditor> OpenAsync(int id,bool print,CancellationToken ct)
    {
        var employee=await actor.CurrentAsync(ct);
        var source=await archive.ReadAsync(id,ct);
        source.Require(definition.Map.Type,id,employee.Id);
        definition.Bind(source);
        var editor=new VacationEditor(employee,directory,calendar,replacements,clock);
        await editor.InitializeAsync(definition,archive,source,print,ct);
        return editor;
    }
}

/// <summary>Правила формы заявления. После каждого асинхронного выбора принимается только последнее поколение.</summary>
public sealed class VacationEditor : IDocumentCompanion<VacationBody>
{
    private readonly IVacationDirectory _directory;
    private readonly IVacationCalendar _calendar;
    private readonly IVacationReplacements _replacements;
    private readonly TimeProvider _clock;
    private long _generation;
    private bool _manual;
    private readonly Dictionary<VacationLookup,long> _selecting=[];
    private long _companyChoice;
    private long _directorChoice;
    private long _period;
    private PeriodChange? _pendingPeriod;
    private string? _periodError;
    private string? _inputError;

    internal VacationEditor(Employee employee,IVacationDirectory directory,IVacationCalendar calendar,
        IVacationReplacements replacements,TimeProvider clock)
    {
        CurrentUser=employee;
        _directory=directory;
        _calendar=calendar;
        _replacements=replacements;
        _clock=clock;
        Roster=new(replacements);
    }

    /// <summary>Сотрудник, прошедший серверную проверку.</summary>
    public Employee CurrentUser { get; }
    /// <summary>Актуальная календарная дата сервера, как в триггере замещения и процедуре ЭФ.</summary>
    public DateOnly Today => DateOnly.FromDateTime(_clock.GetUtcNow().UtcDateTime);
    /// <summary>Единая сессия для шапки и предметных фрагментов.</summary>
    public DocumentSession<VacationBody> Session { get; private set; }=null!;
    /// <summary>Связанные замещения, не являющиеся табличной частью архива.</summary>
    public VacationRoster Roster { get; }
    /// <summary>Выбранный заявитель.</summary>
    public VacationOption? Worker { get; private set; }
    /// <summary>Организация заявления, а не организация пользователя формы.</summary>
    public VacationOption? Company { get; private set; }
    /// <summary>Физическое лицо получателя.</summary>
    public VacationOption? Director { get; private set; }
    /// <summary>Полное и краткое названия вида.</summary>
    public VacationOption? Kind { get; private set; }
    /// <summary>Справочно, без сохранения в реквизитах.</summary>
    public DateOnly? ReturnDay
    {
        get => Session!=null && Session.Raw.Count!=0 ? null : field;
        private set;
    }
    /// <summary>Подстановка не уничтожает ручную правку описания.</summary>
    public bool ManualDescription => _manual;
    /// <summary>Не подтверждать изменения, пока значение зависит от ответа сервера.</summary>
    public bool Calculating => _pendingPeriod!=null || _selecting.Count>0;
    /// <summary>Причина, по которой не завершён пересчёт.</summary>
    public string? InputError => _inputError??_periodError??Roster.Warning;
    /// <summary>Состояние правки внутри модального окна.</summary>
    public bool EditingRow { get; set; }
    /// <summary>Границы видимости для новой и уже сохранённой записи.</summary>
    public bool ShowReplacements => !Session.Print && (Session.Source.HasForm || Roster.Pending || Session.Input.Body.Last>=Today);
    /// <summary>Быстрое добавление не выполняется по несохранённому владельцу.</summary>
    public bool CanAdd => ShowReplacements && !Session.Blocked && !Session.Busy && !Calculating && !Roster.Busy &&
        Session.DescriptionEdit==null && Session.Raw.Count==0 && InputError==null &&
        Roster.Access.Add && Session.Input.Body is { First:not null,EmployeeId:>0,KindId:>0 } &&
        Session.Input.Body.Last>=Today && (!Session.Source.HasForm || !Session.CoreChanged && !Roster.Pending);
    /// <inheritdoc/>
    public long Revision => Roster.Revision + _generation;
    /// <inheritdoc/>
    public bool Pending => Roster.Pending;
    /// <inheritdoc/>
    public bool IndependentChanges => Roster.IndependentChanges;
    /// <inheritdoc/>
    public bool Unknown => Roster.Unknown;

    internal async Task InitializeAsync(DocumentDefinition<VacationBody> definition,IDocumentStore<VacationBody> archive,
        DocumentSnapshot<VacationBody> source,bool print,CancellationToken ct)
    {
        var content=source.Content;
        var body=content.Body;
        var date=content.Header.Date;
        if (!source.HasForm && source.Editable && !print)
        {
            Worker=await FindAsync(new(VacationLookup.Worker,date),CurrentUser.Id,ct);
            if (Worker?.Group==true) Worker=null;
            body=body with { EmployeeId=Worker?.Id,PersonId=Worker?.PersonId };
            Company=await DefaultCompanyAsync(body,Worker,date,ct);
            body=body with { OrganisationId=Company?.Id };
            Director=await DefaultDirectorAsync(body,date,ct);
            body=body with { DirectorId=Director?.Id };
            _manual=source.Id>0 && (!source.Rights.Description || content.Header.Description.Length>0);
            if (source.Id==0) content=content with { Header=content.Header with { Description=Automatic(body) } };
            source=source with { Content=content with { Body=body } };
        }
        else
        {
            Worker=await FindAsync(new(VacationLookup.Worker,date,Historical:true),body.EmployeeId,ct);
            Company=await FindAsync(new(VacationLookup.Company,date,Historical:true),body.OrganisationId,ct);
            Director=await FindAsync(new(VacationLookup.Director,date,Historical:true),body.DirectorId,ct);
            Kind=await FindAsync(new(VacationLookup.Kind,date,Historical:true),body.KindId,ct);
            _manual=content.Header.Description!=Automatic(body);
            if (body.OrganisationId!=null && Company==null)
                _inputError="Не удалось определить территорию сохранённой организации.";
            else ReturnDay=(await VacationPeriod.CalculateAsync(_calendar,VacationDefinition.Region(Company),
                body,PeriodChange.Open,ct)).ReturnDay;
        }
        Session=new(definition,archive,source,source.Id,CurrentUser.Id,print,this);
        if (!print) await Roster.LoadAsync(source,ct);
    }

    /// <inheritdoc/>
    public long AcceptedChanges => Roster.AcceptedChanges;

    /// <inheritdoc/>
    public string? AdditionalInput => System.Text.Json.JsonSerializer.Serialize(new DraftRows(_manual,
        [..Roster.Unsaved.Select(ToDraft)],Roster.Proposed is {} row ? ToDraft(row) : null,Roster.ProposedRemoval));

    private static DraftRow ToDraft(VacationReplacement row) =>
        new(row.LocalId,row.EmployeeId,row.DeputyId,row.First,row.Last,row.Notes,row.State,row.Id,row.Version);

    private sealed record DraftRow(Guid LocalId,int Employee,int Deputy,DateOnly First,DateOnly Last,string Notes,
        ReplacementState State,int? Id=null,DateTime? Version=null);
    private sealed record DraftRows(bool Manual,DraftRow[] Rows,DraftRow? Proposed=null,bool Removing=false);

    /// <inheritdoc/>
    public Task<bool> CanRetainAsync(CancellationToken ct) =>
        Roster.HasReadAccess ? _replacements.CanReadAsync(ct) : Task.FromResult(true);

    /// <inheritdoc/>
    public IEnumerable<string> ForReview(string? input)
    {
        if (Roster.Warning!=null || input==null ||
            System.Text.Json.JsonSerializer.Deserialize<DraftRows>(input) is not {} saved) yield break;
        static string Describe(DraftRow row) =>
            $"сотрудник №{row.Employee}, заместитель №{row.Deputy}, с {row.First:dd.MM.yyyy} по {row.Last:dd.MM.yyyy}. {row.Notes}";
        if (saved.Proposed is {} value)
        {
            var change=saved.Removing ? "Снять" : value.Id.HasValue ? "Изменить" : "Добавить";
            var key=value.Id.HasValue ? $" №{value.Id}" : "";
            yield return $"{change} замещение{key} — {Describe(value)}";
        }
        foreach(var row in saved.Rows)
        {
            // До ответа источника очередь ещё считает отправляемую строку ожидающей.
            var outcome=Session.PendingWrite is { Phase:DocumentPhase.Related } pending && pending.LocalRow==row.LocalId
                ? ReplacementState.Unknown : row.State;
            var state=outcome switch
            {
                ReplacementState.Unknown=>"результат неизвестен",
                ReplacementState.Rejected=>"отклонено",
                _=>"ожидает отправки"
            };
            yield return $"Замещение ({state}) — {Describe(row)}";
        }
    }

    /// <inheritdoc/>
    public async Task RestoreInputAsync(string? input,CancellationToken ct)
    {
        if (input==null || !Session.Editable) return;
        var saved=System.Text.Json.JsonSerializer.Deserialize<DraftRows>(input)
            ?? throw new DocumentRuleException("Не удалось восстановить поля.");
        var b=Session.Input.Body;
        var date=Session.Input.Header.Date;
        Worker=await FindAsync(new(VacationLookup.Worker,date),b.EmployeeId,ct);
        if (Worker?.Group==true || Worker?.Id!=b.EmployeeId || Worker?.PersonId!=b.PersonId)
            throw new DocumentRuleException("Сотрудник черновика недоступен.");
        Company=await FindAsync(Filter(VacationLookup.Company),b.OrganisationId,ct);
        Director=await FindAsync(Filter(VacationLookup.Director),b.DirectorId,ct);
        Kind=await FindAsync(Filter(VacationLookup.Kind),b.KindId,ct);
        if (Company?.Id!=b.OrganisationId || Director?.Id!=b.DirectorId || Kind?.Id!=b.KindId)
            throw new DocumentRuleException("Состав справочников изменился.");
        _manual=saved.Manual;
        ReturnDay=(await VacationPeriod.CalculateAsync(_calendar,VacationDefinition.Region(Company),b,PeriodChange.Open,ct)).ReturnDay;
        var rights=await _replacements.ReadAsync(CurrentUser.Id,Session.Source.Id,b.EmployeeId,ct);
        if (!rights.CanRead && saved.Rows.Length>0) throw new DocumentConflictException();
        Roster.SetAccess(rights.Access);
        var rows=new List<VacationReplacement>();
        foreach (var row in saved.Rows)
        {
            if (row.Id!=null || row.Version!=null) throw new DocumentConflictException();
            var deputy=await FindAsync(Filter(VacationLookup.Deputy),row.Deputy,ct);
            rows.Add(new(row.LocalId,null,0,row.Employee,row.Deputy,deputy?.Name??"Сотрудник недоступен",
                row.First,row.Last,row.Notes,null,deputy==null && row.State==ReplacementState.Pending ?
                    ReplacementState.Rejected : row.State));
        }
        Roster.Restore(rows);
    }

    /// <summary>Фильтр на момент начала одного поиска. Для истории применяется отдельное точечное чтение.</summary>
    public VacationFilter Filter(VacationLookup lookup)
    {
        var b=Session.Input.Body;
        return new(lookup,Session.Input.Header.Date,b.OrganisationId,b.PersonId,b.DirectorId,Worker?.Sex);
    }

    private async Task<VacationOption?> FindAsync(VacationFilter filter,int? id,CancellationToken ct)
    {
        if (id==null) return null;
        return (await _directory.FindAsync(filter,"",1,id,ct)).SingleOrDefault(x=>x.Id==id);
    }

    private async Task<VacationOption?> DefaultCompanyAsync(VacationBody body,VacationOption? worker,
        DateOnly date,CancellationToken ct)
    {
        if (worker==null) return null;
        VacationFilter filter=new(VacationLookup.Company,date,Person:body.PersonId);
        if (worker.EmployerId is >0 && await FindAsync(filter,worker.EmployerId,ct) is { } primary) return primary;
        var companies=await _directory.FindAsync(filter,"",2,null,ct);
        return companies.Count==1 ? companies[0] : null;
    }

    private async Task<VacationOption?> DefaultDirectorAsync(VacationBody body,DateOnly date,CancellationToken ct)
    {
        if (body.OrganisationId==null) return null;
        var people=await _directory.FindAsync(new(VacationLookup.Director,date,body.OrganisationId),"",2,null,ct);
        return people.Count==1 ? people[0] : null;
    }

    private string Automatic(VacationBody body) => VacationDefinition.Describe(Worker?.ShortName,Kind?.ShortName,body);

    /// <summary>Переключает режим описания только по явной команде пользователя.</summary>
    public void Description(string? text)
    {
        if (!Session.Editable) return;
        _manual=text!=null;
        var entry=Session.Input;
        Session.Change(entry with { Header=entry.Header with { Description=text??Automatic(entry.Body) } });
    }

    /// <summary>Внешний результат и встроенный выбор проходят один и тот же серверный фильтр.</summary>
    public async Task<bool> SelectAsync(VacationLookup lookup,int? id,CancellationToken ct)
    {
        if (!Session.Editable || EditingRow || Roster.Busy || lookup==VacationLookup.Deputy) return false;
        var filter=Filter(lookup);
        if (lookup==VacationLookup.Company) _companyChoice++;
        if (lookup==VacationLookup.Director) _directorChoice++;
        var companyChoice=_companyChoice;
        var directorChoice=_directorChoice;
        var generation=++_generation;
        _selecting[lookup]=generation;
        bool Current() => _selecting.GetValueOrDefault(lookup)==generation && !ct.IsCancellationRequested && Session.Editable;
        if (lookup is VacationLookup.Worker or VacationLookup.Company)
        {
            _inputError=null;
            _selecting.Remove(VacationLookup.Director);
            if (lookup==VacationLookup.Worker) _selecting.Remove(VacationLookup.Company);
        }
        try
        {
            var item=await FindAsync(filter,id,ct);
            if (!Current()) return false;
            if (id!=null && (item==null || lookup==VacationLookup.Worker && item.Group ||
                lookup==VacationLookup.Kind && !VacationDefinition.CanUseKind(id.Value,Worker?.Sex)))
            {
                if (lookup==VacationLookup.Worker) SetWorker(null);
                if (lookup==VacationLookup.Company) SetCompany(null);
                throw new DocumentRuleException("Выбранное значение недоступно в текущей области.");
            }
            switch (lookup)
            {
                case VacationLookup.Worker:
                    _selecting.Remove(VacationLookup.Company);
                    _selecting.Remove(VacationLookup.Director);
                    SetWorker(item);
                    if (item!=null)
                    {
                        var company=await DefaultCompanyAsync(Session.Input.Body,item,filter.Date,ct);
                        if (!Current()) return false;
                        if (companyChoice==_companyChoice) SetCompany(company);
                        if (item.Id==Session.Source.Content.Body.EmployeeId || !Session.Source.HasForm)
                        {
                            var rights=await _replacements.ReadAsync(CurrentUser.Id,Session.Source.Id,item.Id,ct);
                            if (!Current()) return false;
                            Roster.SetAccess(rights.Access);
                        }
                    }
                    break;
                case VacationLookup.Company:
                    if (filter.Person!=Session.Input.Body.PersonId) return false;
                    SetCompany(item);
                    break;
                case VacationLookup.Director:
                    if (filter.Organisation!=Company?.Id || filter.Date!=Session.Input.Header.Date) return false;
                    Director=item;
                    Apply(Session.Input.Body with { DirectorId=id });
                    return true;
                case VacationLookup.Kind:
                    Kind=item;
                    Apply(Session.Input.Body with { KindId=id });
                    Roster.UpdateNotes(item?.Name??"");
                    return true;
                default:
                    return false;
            }
            var owner=Session.Input.Body.OrganisationId;
            var director=await DefaultDirectorAsync(Session.Input.Body,filter.Date,ct);
            if (!Current()) return false;
            if (directorChoice==_directorChoice && owner==Session.Input.Body.OrganisationId && Director==null &&
                !_selecting.ContainsKey(VacationLookup.Director))
            {
                Director=director;
                Apply(Session.Input.Body with { DirectorId=director?.Id });
            }
            await RecalculateAsync(_pendingPeriod??PeriodChange.Company,ct);
            return Current();
        }
        catch (Exception) when (!Current()) { return false; }
        catch
        {
            if (lookup is VacationLookup.Worker or VacationLookup.Company)
            {
                if (lookup==VacationLookup.Worker && Worker?.Id!=id) SetWorker(null);
                if (lookup==VacationLookup.Company && Company?.Id!=id) SetCompany(null);
                _inputError="Не удалось обновить зависимые данные. Проверьте выбор.";
            }
            throw;
        }
        finally { if (_selecting.GetValueOrDefault(lookup)==generation) _selecting.Remove(lookup); }
    }

    private void SetWorker(VacationOption? worker)
    {
        Session.SetRaw(nameof(VacationBody.OrganisationId),null);
        Session.SetRaw(nameof(VacationBody.DirectorId),null);
        if (worker?.Sex!=Worker?.Sex) Session.SetRaw(nameof(VacationBody.KindId),null);
        Worker=worker;
        Company=Director=null;
        ReturnDay=null;
        Roster.SetAccess(new(false,false,false));
        if (Kind!=null && !VacationDefinition.CanUseKind(Kind.Id,worker?.Sex))
        {
            Kind=null;
            Roster.UpdateNotes("");
        }
        Apply(Session.Input.Body with { EmployeeId=worker?.Id,PersonId=worker?.PersonId,OrganisationId=null,
            DirectorId=null,KindId=Kind?.Id });
    }

    private void SetCompany(VacationOption? item)
    {
        Session.SetRaw(nameof(VacationBody.DirectorId),null);
        Company=item;
        Director=null;
        ReturnDay=null;
        Apply(Session.Input.Body with { OrganisationId=item?.Id,DirectorId=null });
    }

    /// <summary>Пересматривает список руководителей и сроки действия связей при изменении даты документа.</summary>
    public async Task DateChangedAsync(CancellationToken ct)
    {
        if (!Session.Editable || EditingRow || Roster.Busy || ct.IsCancellationRequested) return;
        var date=Session.Input.Header.Date;
        var generation=++_generation;
        _selecting.Remove(VacationLookup.Worker);
        _selecting.Remove(VacationLookup.Company);
        _selecting[VacationLookup.Director]=generation;
        var body=Session.Input.Body;
        Director=null;
        Apply(body with { DirectorId=null });
        try
        {
            var director=await FindAsync(new(VacationLookup.Director,date,body.OrganisationId),body.DirectorId,ct)
                ?? await DefaultDirectorAsync(body,date,ct);
            if (_selecting.GetValueOrDefault(VacationLookup.Director)!=generation || ct.IsCancellationRequested ||
                !Session.Editable || date!=Session.Input.Header.Date) return;
            Director=director;
            Apply(Session.Input.Body with { DirectorId=director?.Id });
        }
        finally
        {
            if (_selecting.GetValueOrDefault(VacationLookup.Director)==generation) _selecting.Remove(VacationLookup.Director);
        }
        if (!Calculating) await Session.ValidateAsync(ct);
    }

    private void Apply(VacationBody body)
    {
        var header=Session.Input.Header;
        Session.Change(Session.Input with { Body=body, Header=_manual ? header : header with { Description=Automatic(body) } });
    }

    /// <summary>Принимает только последнюю правку периода независимо от выбора вида и работника.</summary>
    public async Task PeriodAsync(PeriodChange change,DateOnly? day,int? days,CancellationToken ct)
    {
        if (!Session.Editable || EditingRow || Roster.Busy) return;
        var body=Session.Input.Body;
        Apply(change switch
        {
            PeriodChange.First => body with { First=day },
            PeriodChange.Last => body with { Last=day },
            PeriodChange.Days => body with { Days=days },
            _ => body
        });
        await RecalculateAsync(change,ct);
    }

    private async Task RecalculateAsync(PeriodChange change,CancellationToken ct)
    {
        var ticket=++_period;
        _generation++;
        _periodError=null;
        _pendingPeriod=change;
        ReturnDay=null;
        try
        {
            var result=await VacationPeriod.CalculateAsync(_calendar,VacationDefinition.Region(Company),Session.Input.Body,change,ct);
            if (ticket!=_period || ct.IsCancellationRequested || !Session.Editable) return;
            ReturnDay=result.ReturnDay;
            // Позднее изменение вида, работника или описания не принадлежит календарю.
            Apply(Session.Input.Body with { First=result.Body.First,Days=result.Body.Days,Last=result.Body.Last });
        }
        catch (Exception) when (ticket!=_period || ct.IsCancellationRequested) { }
        catch
        {
            _periodError="Период не подтверждён календарём. Проверьте даты.";
            throw;
        }
        finally { if (ticket==_period) _pendingPeriod=null; }
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<DocumentIssue>> CheckAsync(DocumentSnapshot<VacationBody> original,
        DocumentContent<VacationBody> input,CancellationToken ct)
    {
        var b=input.Body;
        var date=input.Header.Date;
        var problems=new List<DocumentIssue>();
        if (Calculating || EditingRow || Roster.Busy) problems.Add(new("pending","Дождитесь завершения ввода."));
        if ((_inputError??_periodError) is {} error) problems.Add(new("input",error));
        if (original.Id==0 && original.Type.AutoDate && Today!=date) problems.Add(new("date","Начался новый день. Обновите заявление."));
        foreach (var (key,day) in new[]{ (nameof(b.First),b.First),(nameof(b.Last),b.Last) })
        {
            if (day<Today) problems.Add(new(key,"дата уже прошла",false,false));
            if (day<date) problems.Add(new(key,"дата меньше даты документа",false));
        }
        problems.AddRange(Roster.Validate(b,Today,original.Content.Body));
        if (b.EmployeeId==null || b.OrganisationId==null) return problems;
        var worker=await FindAsync(new(VacationLookup.Worker,date),b.EmployeeId,ct);
        if (worker==null || worker.Group || worker.PersonId!=b.PersonId)
            problems.Add(new(nameof(b.EmployeeId),"Проверьте сотрудника и связанное физическое лицо."));
        var company=await FindAsync(new(VacationLookup.Company,date,Person:b.PersonId,Director:b.DirectorId),b.OrganisationId,ct);
        if (company==null) problems.Add(new(nameof(b.OrganisationId),"Организация недоступна на дату документа."));
        if (b.DirectorId!=null && await FindAsync(new(VacationLookup.Director,date,b.OrganisationId),b.DirectorId,ct)==null)
            problems.Add(new(nameof(b.DirectorId),"Руководитель недоступен на дату документа."));
        if (b.KindId!=null && (!VacationDefinition.CanUseKind(b.KindId.Value,worker?.Sex) ||
            await FindAsync(new(VacationLookup.Kind,date,Sex:worker?.Sex),b.KindId,ct)==null))
            problems.Add(new(nameof(b.KindId),"Для сотрудника недоступен этот вид отпуска."));
        var facts=await _directory.CheckAsync(b,date,ct);
        if (!facts.Staff) problems.Add(new(nameof(b.OrganisationId),"не соответствует штатному расписанию указанной организации",false));
        if (b.DirectorId!=null && !facts.FirstSignature) problems.Add(new(nameof(b.DirectorId),"не имеет права первой подписи в указанной организации",false));
        if (!facts.WorkerValid && b.PersonId!=null) problems.Add(new(nameof(b.EmployeeId),"не существует на дату документа",false));
        if (b.DirectorId!=null && !facts.DirectorValid) problems.Add(new(nameof(b.DirectorId),"не существует на дату документа",false));
        if (!facts.CompanyValid) problems.Add(new(nameof(b.OrganisationId),"не существует на дату документа",false));
        if (company!=null && b.First!=null && b.Last!=null && b.First<=b.Last && b.Days is >=1 and <=1095 &&
            (!original.HasForm || b.First!=original.Content.Body.First || b.Last!=original.Content.Body.Last ||
             b.Days!=original.Content.Body.Days || b.OrganisationId!=original.Content.Body.OrganisationId))
        {
            var checkedDates=await VacationPeriod.CalculateAsync(_calendar,VacationDefinition.Region(company),b,PeriodChange.Last,ct);
            if (checkedDates.Body.Days!=b.Days)
                problems.Add(new(nameof(b.Days),"Календарь изменился. Проверьте продолжительность отпуска."));
        }
        return problems;
    }

    /// <inheritdoc/>
    public bool PreventDeletion => Roster.Warning!=null || Roster.Rows.Any();

    /// <inheritdoc/>
    public Task VerifyAsync(DocumentSnapshot<VacationBody> original,DocumentContent<VacationBody> input,
        DocumentIntent intent,CancellationToken ct)
    {
        if (original.Id==0 && !Roster.Pending) return Task.CompletedTask;
        if (Roster.Warning!=null && !Roster.Pending && intent is DocumentIntent.Ok or DocumentIntent.Apply &&
            original.Content.Body==input.Body) return Task.CompletedTask;
        return Roster.VerifyAsync(original,input.Body,ct);
    }

    /// <inheritdoc/>
    public Task FlushAsync(DocumentSnapshot<VacationBody> saved,CancellationToken ct) => Roster.FlushAsync(Session,saved,ct);
}
