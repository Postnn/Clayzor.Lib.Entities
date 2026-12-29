using Microsoft.Data.SqlClient;

namespace Clayzor.Lib.Entities.Documents;

/// <summary>Фаза, во время которой подтверждение может быть потеряно независимо от других записей.</summary>
public enum DocumentPhase
{
    /// <summary>Номер, шапка, тело, ссылки и транзакционные позиции.</summary>
    Document,
    /// <summary>Самостоятельное описание.</summary>
    Description,
    /// <summary>Установка подписи.</summary>
    Signing,
    /// <summary>Снятие конкретной подписи.</summary>
    Revocation,
    /// <summary>Самостоятельная строка другой области.</summary>
    Related,
    /// <summary>Удаление ЭФ.</summary>
    Deletion
}

/// <summary>Только запрет повтора в защищённом вводе текущего редактора. Не содержит разрешения повторить действие.</summary>
public sealed record DocumentPending(DocumentPhase Phase,int Target,Guid? LocalRow=null,int? RowId=null,
    int? EmployeeFor=null,SignatureKind? Kind=null)
{
    /// <summary>Причина блокировки после утраты подтверждения.</summary>
    public string Message => Phase switch
    {
        DocumentPhase.Signing=>$"Документ №{Target} сохранён. Результат добавления подписи неизвестен.",
        DocumentPhase.Revocation=>$"Результат снятия подписи №{RowId} документа №{Target} неизвестен.",
        DocumentPhase.Related=>$"Документ №{Target} сохранён. Результат записи связанной строки неизвестен.",
        DocumentPhase.Description=>$"Результат изменения описания документа №{Target} неизвестен.",
        DocumentPhase.Deletion=>$"Результат удаления электронной формы №{Target} неизвестен.",
        _=>Target==0 ? "Результат создания документа неизвестен." : $"Результат записи документа №{Target} неизвестен."
    };
}

/// <summary>Защита ввода при отправке одной независимой фазы.</summary>
public sealed partial class DocumentSession<T> where T:class
{
    private DocumentPending? _sending,_uncertain;

    /// <summary>Сохраняется и во время ожидания. После потери сессии даже отправленная команда требует сверки.</summary>
    public DocumentPending? PendingWrite => _uncertain??_sending;

    /// <summary>Перед любой потенциальной записью оболочка подтверждает сохранность ввода в живом редакторе.</summary>
    public Func<CancellationToken,Task>? ProtectInputAsync { private get; set; }

    /// <summary>Освобождает защиту одной фазы только после определённого исхода или отмены до отправки.</summary>
    public Action? ReleaseProtection { private get; set; }

    /// <summary>Восстановление может только запретить действие, но не снять существующий запрет.</summary>
    public void BlockUncertain(DocumentPending pending)
    {
        if (!Enum.IsDefined(pending.Phase) || pending.Target<0 || Source.Id!=0 && pending.Target!=Source.Id ||
            pending.Phase!=DocumentPhase.Document && Source.Id==0)
            throw new DocumentConflictException();
        _uncertain??=pending;
    }

    internal async Task<TResult> SendAsync<TResult>(DocumentPending pending,Func<Task<TResult>> send,CancellationToken ct)
    {
        if (Blocked || _sending!=null) throw new DocumentRuleException("Повтор записи заблокирован.");
        var revision=Revision;
        _sending=pending;
        try
        {
            if (ProtectInputAsync!=null)
            {
                try { await ProtectInputAsync(ct); }
                catch (Exception ex) { throw new DocumentWriteException("Не удалось защитить ввод. Команда не отправлена.",false,ex); }
            }
            ct.ThrowIfCancellationRequested();
            if (Blocked || revision!=Revision)
                throw new DocumentRuleException("Ввод изменился. Команда не отправлена.");
            try { return await send(); }
            catch (Exception error)
            {
                var uncertain=error switch
                {
                    DocumentWriteException write=>write.Uncertain,
                    DocumentRuleException or DocumentConflictException or SqlException { Number:229 or 230 }=>false,
                    _=>true
                };
                if (uncertain) _uncertain=pending;
                throw;
            }
        }
        finally
        {
            _sending=null;
            if (_uncertain==null) ReleaseProtection?.Invoke();
        }
    }
}
