using System.Collections.Immutable;

namespace Clayzor.Lib.Entities.Documents.Vacation;

/// <summary>Состояние отдельной строки независимо от успешного сохранения ЭФ.</summary>
public enum ReplacementState
{
    /// <summary>Ожидает записи.</summary>
    Pending,
    /// <summary>Есть подтверждённый ключ.</summary>
    Saved,
    /// <summary>Запись отклонена, необходимо явное исправление.</summary>
    Rejected,
    /// <summary>Исход неизвестен, повтор невозможен.</summary>
    Unknown
}

/// <summary>Замещение. В редакторе обе даты включительны.</summary>
public sealed record VacationReplacement(Guid LocalId,int? Id,int DocumentId,int EmployeeId,int DeputyId,
    string Name,DateOnly First,DateOnly Last,string Notes,DateTime? Version,ReplacementState State)
{
    /// <summary>Исключительная граница хранилища. Не зависит от рабочих дней.</summary>
    public DateOnly Until => Last.AddDays(1);

    /// <summary>Даты строки выводятся только для части отпуска.</summary>
    public string Period(VacationBody owner) => owner.First==First && owner.Last==Last
        ? "" : $"с {First:dd.MM.yyyy} по {Last:dd.MM.yyyy}";

    /// <summary>Выбор сам по себе не изменяет список. Вызывается только командой добавления.</summary>
    public static VacationReplacement New(VacationBody owner,VacationOption deputy,string notes,DateOnly today)
    {
        if (owner.First is not { } first || owner.Last is not { } end || first>end || owner.EmployeeId is not >0)
            throw new DocumentRuleException("Не установлены даты начала и конца отпуска.");
        if (first<=today && today<end) first=today.AddDays(1);
        var last=DateOnly.FromDayNumber(Math.Min(end.DayNumber,first.DayNumber+29));
        return new(Guid.NewGuid(),null,0,owner.EmployeeId.Value,deputy.Id,deputy.Name,first,last,
            notes,null,ReplacementState.Pending);
    }

    /// <summary>Нельзя менять прошлую историю или перемещать начало действующей записи.</summary>
    public void Validate(VacationBody body,DateOnly today,VacationReplacement? original=null)
    {
        if (LocalId==Guid.Empty || Id is <=0 || EmployeeId<=0 || EmployeeId!=body.EmployeeId)
            throw new DocumentRuleException("Замещение относится к другому сотруднику. Проверьте состав.");
        if (DeputyId<=0 || DeputyId==EmployeeId)
            throw new DocumentRuleException("Сотрудник не может замещать сам себя.");
        if (Last.DayNumber-First.DayNumber is <0 or >=30)
            throw new DocumentRuleException("Время замещения должно быть в диапазоне от 1 до 30 дней.");
        if (body.First==null || body.Last==null || First<body.First || Last>body.Last)
            throw new DocumentRuleException("Даты замещения не соответствуют датам отпуска.");
        if (string.IsNullOrWhiteSpace(Notes) || Notes.Length>300 || !DocumentValues.Representable(Notes))
            throw new DocumentRuleException("Проверьте примечание к замещению.");
        if (original is { Id:>0 })
        {
            if (original.Id!=Id || original.EmployeeId!=EmployeeId || original.DeputyId!=DeputyId ||
                original.DocumentId!=DocumentId || original.Version!=Version || original.Notes!=Notes ||
                original.Last<=today || original.First<=today && (First!=original.First || Last<today))
                throw new DocumentRuleException("Изменение сохранённого замещения недоступно.");
        }
        if (First<today && (original?.Id==null || original.First>today))
            throw new DocumentRuleException("Дата начала нового замещения не должна быть в прошлом.");
    }
}

/// <summary>Допуски редактирования в DS_user. Не выводятся из подписей документа.</summary>
public sealed record ReplacementAccess(bool Add,bool Edit,bool Delete);

/// <summary>Согласованное чтение самостоятельной области.</summary>
public sealed record ReplacementSnapshot(ReplacementAccess Access,ImmutableArray<VacationReplacement> Rows,bool CanRead=true);

/// <summary>Каждый вызов изменения относится ровно к одной записи DS_user.</summary>
public interface IVacationReplacements
{
    /// <summary>Повторная проверка чтения без поиска подтверждения записи по содержимому таблицы.</summary>
    Task<bool> CanReadAsync(CancellationToken ct);
    /// <summary>Читает все строки выбранного документа, в том числе без доступного имени.</summary>
    Task<ReplacementSnapshot> ReadAsync(int actor,int documentId,int? employeeId,CancellationToken ct);
    /// <summary>Проверяет подтверждённый документ, исполнителя и версию перед изменением. Null — удаление будущей строки.</summary>
    Task<VacationReplacement?> ApplyAsync(DocumentSnapshot<VacationBody> owner,VacationReplacement? before,
        VacationReplacement? after,CancellationToken ct);
}

/// <summary>Независимый список одной формы. Очередь строится в порядке добавления, сортировка сетки не влияет на запись.</summary>
public sealed class VacationRoster(IVacationReplacements data)
{
    private int _writing;
    // Отдельно от подтверждённого состава и очереди повторяемых строк. Только для сверки пользователем.
    internal VacationReplacement? Proposed { get; private set; }
    internal bool ProposedRemoval { get; private set; }
    internal bool HasReadAccess { get; private set; }
    private ImmutableArray<VacationReplacement> _rows=[];
    /// <summary>Пользовательская ревизия. Принятие серверного ключа не является правкой.</summary>
    public long Revision { get; private set; }
    /// <summary>Наличие ещё не подтверждённых действий.</summary>
    public bool Pending => _rows.Any(x=>x.State!=ReplacementState.Saved);
    /// <summary>Исход хотя бы одного действия требует внешней сверки.</summary>
    public bool Unknown { get; private set; }
    /// <summary>Идёт запись строки.</summary>
    public bool Busy => Volatile.Read(ref _writing)!=0;
    /// <summary>Отдельные принятые действия для межоконного оповещения о частичных результатах.</summary>
    public long AcceptedChanges { get; private set; }

    /// <summary>При отмене основной формы такие изменения не откатываются.</summary>
    public bool IndependentChanges { get; private set; }
    /// <summary>Причина недоступности области. Неполные сведения нельзя считать пустым списком.</summary>
    public string? Warning { get; private set; }

    /// <summary>Текущая доступность команд.</summary>
    public ReplacementAccess Access { get; private set; }=new(false,false,false);
    /// <summary>Отображаемый набор.</summary>
    public IEnumerable<VacationReplacement> Rows => _rows.OrderBy(x=>x.Name).ThenBy(x=>x.First).ThenBy(x=>x.Last);

    /// <summary>Порядок введённых строк для черновика не зависит от порядка в таблице.</summary>
    internal ImmutableArray<VacationReplacement> Unsaved => [.._rows.Where(x=>x.Id==null)];

    /// <summary>Восстановление не выполняет DML и не меняет исходного владельца. Сомнительная строка не становится новой.</summary>
    internal void Restore(IEnumerable<VacationReplacement> pending)
    {
        if (Pending || Busy || Unknown) throw new DocumentConflictException();
        var rows=_rows;
        foreach (var row in pending)
        {
            if (row.Id!=null || row.Version!=null || row.LocalId==Guid.Empty || row.EmployeeId<=0 ||
                row.DeputyId<=0 || row.DocumentId!=0 || !Enum.IsDefined(row.State) || row.State==ReplacementState.Saved ||
                rows.Any(x=>x.LocalId==row.LocalId)) throw new DocumentConflictException();
            // При новом чтении могла появиться подтверждённая строка. Не угадываем исход по совпадению.
            var overlaps=rows.Any(x=>x.Id!=null && x.EmployeeId==row.EmployeeId && x.DeputyId==row.DeputyId &&
                x.First<=row.Last && row.First<=x.Last);
            rows=rows.Add(overlaps ? row with { State=ReplacementState.Unknown } : row);
        }
        _rows=rows;
        Unknown=_rows.Any(x=>x.State==ReplacementState.Unknown);
        Revision++;
    }

    /// <summary>Первоначальное чтение. Не является разрешением на продолжение записи.</summary>
    public async Task LoadAsync(DocumentSnapshot<VacationBody> owner,CancellationToken ct)
    {
        if (Busy || Pending || Unknown) throw new DocumentRuleException("Проверьте незавершённые замещения.");
        var loaded=await data.ReadAsync(owner.Actor,owner.Id,owner.Content.Body.EmployeeId,ct);
        ct.ThrowIfCancellationRequested();
        if (loaded.Rows.Any(x=>x.DocumentId!=owner.Id || x.Id is not >0 || x.Version==null ||
            x.State!=ReplacementState.Saved) || loaded.Rows.DistinctBy(x=>x.Id).Count()!=loaded.Rows.Length)
            throw new DocumentRuleException("Неверная принадлежность или состав замещений.");
        HasReadAccess=loaded.CanRead;
        _rows=HasReadAccess ? loaded.Rows : [];
        Warning=!loaded.CanRead ? "Нет доступа к списку замещений." :
            loaded.Rows.Any(x=>x.EmployeeId!=owner.Content.Body.EmployeeId) ?
                "В списке есть замещение другого сотрудника. Требуется сверка." : null;
        Access=Warning==null ? loaded.Access : new(false,false,false);
    }

    /// <summary>Сравниваем только серверную часть, включая изменения из другой вкладки без обновления архива.</summary>
    public bool SameSavedRows(IEnumerable<VacationReplacement> rows)
    {
        static IEnumerable<VacationReplacement> Saved(IEnumerable<VacationReplacement> source) =>
            source.Where(x=>x.Id!=null).OrderBy(x=>x.Id).Select(x=>x with { LocalId=Guid.Empty,Name="" });
        return Saved(_rows).SequenceEqual(Saved(rows));
    }

    /// <summary>Перепроверяет состав на целевом ключе и права на ещё не записанные операции.</summary>
    internal async Task VerifyAsync(DocumentSnapshot<VacationBody> owner,VacationBody input,CancellationToken ct)
    {
        if (Warning!=null) throw new DocumentRuleException(Warning);
        var fresh=await data.ReadAsync(owner.Actor,owner.Id,input.EmployeeId,ct);
        if (!fresh.CanRead || !SameSavedRows(fresh.Rows)) throw new DocumentConflictException();
        if (Pending && !fresh.Access.Add)
            throw new DocumentRuleException("Право добавлять замещения изменилось. Обновите заявление.");
    }

    /// <summary>При смене заявителя обновляются полномочия, без переназначения строк.</summary>
    internal void SetAccess(ReplacementAccess access) => Access=Warning==null ? access : new(false,false,false);

    /// <summary>Меняет примечание только у ещё не записанных строк.</summary>
    public void UpdateNotes(string text)
    {
        if (Unknown || Busy) return;
        if (_rows.Any(x=>x.Id==null && x.Notes!=text))
        {
            _rows=[.._rows.Select(x=>x.Id==null ? x with { Notes=text } : x)];
            Revision++;
        }
    }

    /// <summary>Полный контроль, даже если изменённые строки скрыты текущими датами.</summary>
    public IEnumerable<DocumentIssue> Validate(VacationBody body,DateOnly today,VacationBody original)
    {
        foreach (var row in _rows)
        {
            var key=$"replacements/{row.LocalId:N}";
            if (row.Id==null)
            {
                if (row.State!=ReplacementState.Pending)
                    yield return new(key,row.State==ReplacementState.Unknown ?
                        "Результат замещения неизвестен." : "Исправьте или уберите отклонённое замещение.");
                if (!Access.Add) yield return new(key,"Недостаточно прав для добавления замещения.");
                string? error=null;
                try { Check(row,body,today,null); } catch(DocumentRuleException ex) { error=ex.Message; }
                if (error!=null) yield return new(key,error);
            }
            else if (body.EmployeeId!=original.EmployeeId ||
                (body.First!=original.First || body.Last!=original.Last) &&
                (body.First==null || row.First<body.First || body.Last==null || row.Last>body.Last))
                yield return new(key,"Сначала согласуйте изменения с сохранёнными замещениями.");
        }
    }

    private void Check(VacationReplacement row,VacationBody body,DateOnly today,VacationReplacement? original)
    {
        row.Validate(body,today,original);
        if (_rows.Any(other=>other.LocalId!=row.LocalId && other.EmployeeId==row.EmployeeId && other.DeputyId==row.DeputyId
            && other.First<=row.Last && row.First<=other.Last))
            throw new DocumentRuleException("У сотрудника уже есть замещение на эти даты.");
    }

    /// <summary>У нового документа строки локальны. У существующего команда выполняется немедленно.</summary>
    public async Task ChangeAsync(DocumentSession<VacationBody> session,DateOnly today,VacationReplacement? original,
        VacationReplacement? desired,CancellationToken ct)
    {
        if (session.Blocked || session.Busy || session.DescriptionEdit!=null || Unknown || Busy || Warning!=null ||
            desired!=null && session.Raw.Count>0 ||
            original==null && desired==null || original!=null && !_rows.Contains(original) ||
            original!=null && desired!=null && (desired.LocalId!=original.LocalId || desired.DeputyId!=original.DeputyId ||
                desired.EmployeeId!=original.EmployeeId || desired.Id!=original.Id || desired.Notes!=original.Notes))
            throw new DocumentRuleException("Команда замещения устарела.");
        var local=original is { Id:null } || session.Source.Id==0 || !session.Source.HasForm;
        if (original==null && (desired!.Id!=null || !Access.Add || _rows.Any(x=>x.LocalId==desired.LocalId)) ||
            original?.Id!=null && (original.Last<=today || (desired==null ? !Access.Delete : !Access.Edit)))
            throw new DocumentRuleException("Изменение замещения недоступно.");
        if (desired!=null) Check(desired,session.Input.Body,today,original);
        if (local)
        {
            if (original?.Id!=null) throw new DocumentRuleException("Сохранённая строка не является черновой.");
            Replace(original,desired is null ? null : desired with { State=ReplacementState.Pending });
            Revision++;
            return;
        }
        if (session.CoreChanged || session.Raw.Count>0 || Pending)
            throw new DocumentRuleException("Сначала завершите изменения документа и незаписанных строк.");
        await WriteAsync(session.Source,original,desired,ct,session,true);
        Revision++;
    }

    private void Replace(VacationReplacement? current,VacationReplacement? row)
    {
        if (current==null) _rows=_rows.Add(row!);
        else if (row==null) _rows=_rows.Remove(current);
        else _rows=_rows.Replace(current,row);
    }

    private async Task WriteAsync(DocumentSnapshot<VacationBody> saved,VacationReplacement? original,
        VacationReplacement? desired,CancellationToken ct,DocumentSession<VacationBody> editor,bool immediate=false)
    {
        if (Interlocked.CompareExchange(ref _writing,1,0)!=0) throw new DocumentRuleException("Замещение уже записывается.");
        var local=original is { Id:null };
        var started=false;
        try
        {
            if (immediate)
            {
                var revision=editor.Revision;
                await VerifyAsync(saved,editor.Input.Body,ct);
                if (revision!=editor.Revision || editor.Blocked || editor.Busy || editor.DescriptionEdit!=null)
                    throw new DocumentConflictException();
            }
            if (immediate)
            {
                Proposed=desired??original;
                ProposedRemoval=desired==null;
            }
            var target=original??desired!;
            var pending=new DocumentPending(DocumentPhase.Related,saved.Id,target.LocalId,target.Id,target.DeputyId);
            var result=await editor.SendAsync(pending,async ()=>
            {
                started=true;
                var receipt=await data.ApplyAsync(saved,local ? null : original,desired,ct);
                // До проверки квитанции фаза ещё не завершена и снимок должен оставаться защищённым.
                if (desired!=null && receipt==null || receipt!=null && (receipt.Id is not >0 || receipt.DocumentId!=saved.Id ||
                    receipt.EmployeeId!=saved.Content.Body.EmployeeId || receipt.Version==null ||
                    receipt.LocalId!=target.LocalId || receipt.DeputyId!=target.DeputyId ||
                    receipt.State!=ReplacementState.Saved || original?.Id!=null && receipt.Id!=original.Id))
                    throw new DocumentWriteException("База не подтвердила ключ замещения.",true,new InvalidOperationException());
                return receipt;
            },ct);
            Replace(original,result);
            IndependentChanges=true;
            AcceptedChanges++;
        }
        catch (Exception ex)
        {
            Unknown=started && ex switch
            {
                DocumentWriteException write => write.Uncertain,
                DocumentRuleException or DocumentConflictException => false,
                _ => true
            };
            if (local) Replace(original,original! with { State=Unknown?ReplacementState.Unknown:ReplacementState.Rejected });
            throw;
        }
        finally
        {
            if (!Unknown) { Proposed=null; ProposedRemoval=false; }
            Volatile.Write(ref _writing,0);
        }
    }

    /// <summary>Только по явному действию. Останавливается на первой ошибке без повторения уже принятых строк.</summary>
    internal async Task FlushAsync(DocumentSession<VacationBody> session,DocumentSnapshot<VacationBody> saved,CancellationToken ct)
    {
        if (!saved.HasForm || saved.Id<=0 || Unknown || _rows.Any(x=>x.State==ReplacementState.Rejected))
            throw new DocumentRuleException("Проверьте незаписанные замещения.");
        var revision=Revision;
        foreach (var row in _rows.Where(x=>x.State==ReplacementState.Pending))
        {
            if (Revision!=revision) throw new DocumentRuleException("Список замещений изменился.");
            ct.ThrowIfCancellationRequested();
            await WriteAsync(saved,row,row,ct,session);
        }
    }
}
