using System.Collections.Immutable;

namespace Clayzor.Lib.Entities.Documents;

/// <summary>Вид архивной подписи электронной формы.</summary>
public enum SignatureKind : byte
{
    /// <summary>Обычная подпись.</summary>
    Ordinary = 0,
    /// <summary>Завершение.</summary>
    Final = 1
}

/// <summary>Отдельные разрешения из подтверждённого договора процедуры.</summary>
[Flags]
public enum SignAccess
{
    /// <summary>Нет разрешения.</summary>
    None = 0,
    /// <summary>Разрешена обычная подпись.</summary>
    Ordinary = 1,
    /// <summary>Разрешено завершение.</summary>
    Final = 2
}

/// <summary>Представляемый сотрудник из разрешённой серверной выборки.</summary>
public sealed record SigningPerson(int Id,string Name);

/// <summary>Независимый факт из таблицы подписей, включая область изображения.</summary>
public sealed record SignFact(int Id,int DocumentId,int? ImageId,int Actor,int EmployeeFor,DateTime AtUtc,SignatureKind Kind);

/// <summary>Проверенная строка истории. Неположительные идентификаторы относятся к служебным событиям.</summary>
public sealed record DocumentSignature(SignFact Fact,string Text,string ActorName,string ForName,bool Removable)
{
    /// <summary>Имя фактического автора и представляемого различаются.</summary>
    public bool IsDelegated => Fact.Actor!=Fact.EmployeeFor;

    /// <summary>Служебное событие не выдаётся за реальную подпись.</summary>
    public string? KindText => Fact.Id<=0 ? null : Fact.Kind==SignatureKind.Final ? "Завершающая подпись" : "Обычная подпись";

    /// <summary>Имена могут быть пустыми или совпадать. Коды сотрудников проверены по независимым фактам.</summary>
    public string Confirmation(string time)
    {
        static string Person(string name,int id) => string.IsNullOrWhiteSpace(name) ? $"сотрудник №{id}" : $"{name} (№{id})";
        return $"Документ №{Fact.DocumentId}. {KindText} №{Fact.Id} от {time}. " +
            $"Подписал {Person(ActorName,Fact.Actor)} за {Person(ForName,Fact.EmployeeFor)}.";
    }
}

/// <summary>Полный снимок подписей именно ЭФ вместе с допуском, в том числе при нуле строк.</summary>
public sealed class DocumentSignatures
{
    /// <summary>Числовой OUTPUT процедуры без приведения к bool.</summary>
    public short? Output { get; }
    /// <summary>Разрешения из проверенной конфигурации, ограниченные правом INSERT.</summary>
    public SignAccess Access { get; }
    /// <summary>Разрешённые представители текущего актора.</summary>
    public ImmutableArray<SigningPerson> Representatives { get; }
    /// <summary>События в порядке выдачи процедуры.</summary>
    public ImmutableArray<DocumentSignature> History { get; }
    /// <summary>Только реальные строки ЭФ защищают её тело.</summary>
    public bool Signed => History.Any(x=>x.Fact.Id>0);
    /// <summary>Наличие хотя бы одной завершающей подписи.</summary>
    public bool Finished => History.Any(x=>x.Fact.Id>0 && x.Fact.Kind==SignatureKind.Final);

    /// <summary>Сверяет два источника и независимые права. Неизвестный код не расширяет допуск.</summary>
    public DocumentSignatures(int id,short? output,IReadOnlyDictionary<short,SignAccess> mapping,
        IEnumerable<DocumentSignature> history,IEnumerable<SignFact> facts,IEnumerable<SigningPerson> representatives,
        bool insert,bool delete)
    {
        Output=output;
        Access=insert && output is >=-1 and <=2 && mapping.TryGetValue(output.Value,out var access) &&
               (access & ~(SignAccess.Ordinary | SignAccess.Final))==0 ? access : SignAccess.None;
        History=[..history.Select(row=>row with { Removable=delete && row.Removable && row.Fact.Id>0 })];
        Representatives=[..representatives.OrderBy(x=>x.Id)];
        var real=History.Select(x=>x.Fact).Where(x=>x.Id>0).OrderBy(x=>x.Id).ToArray();
        if (History.Any(x=>x.Fact.DocumentId!=id || x.Fact.ImageId!=null || x.Fact.Id < -1) ||
            History.DistinctBy(x=>x.Fact.Id).Count()!=History.Length ||
            real.Any(x=>id<=0 || x.Actor<=0 || x.EmployeeFor<=0 || !Enum.IsDefined(x.Kind) || x.AtUtc==default) ||
            !real.SequenceEqual(facts.Where(x=>x.ImageId==null).OrderBy(x=>x.Id)) ||
            Representatives.Any(x=>x.Id<=0 || string.IsNullOrWhiteSpace(x.Name)) ||
            Representatives.DistinctBy(x=>x.Id).Count()!=Representatives.Length)
            throw new DocumentRuleException("История подписей неполна или изменилась. Обновите документ.");
    }

    /// <summary>Нет подписей до первого сохранения. Фактический допуск ещё неизвестен.</summary>
    public static DocumentSignatures Empty { get; } = new(0,null,ImmutableDictionary<short,SignAccess>.Empty,[],[],[],false,false);

    /// <summary>Проверка точного вида подписи, до выбора представляемого.</summary>
    public bool Allows(SignatureKind kind) => !Finished && Representatives.Length>0 && (kind switch
    {
        SignatureKind.Ordinary => Access.HasFlag(SignAccess.Ordinary),
        SignatureKind.Final => Access.HasFlag(SignAccess.Final),
        _ => false
    });

    /// <summary>Сравнивает допуск и каждый факт без предположения о последней строке.</summary>
    public bool Same(DocumentSignatures other) => Output==other.Output && Access==other.Access &&
        Representatives.SequenceEqual(other.Representatives) && History.SequenceEqual(other.History);

    /// <summary>Только одна строка подтверждённого документа с действующим разрешением.</summary>
    public DocumentSignature RequireRemoval(int documentId,int id)
    {
        var row=History.SingleOrDefault(x=>x.Fact.Id==id);
        return id>0 && row is { Removable:true } && row.Fact.DocumentId==documentId && row.Fact.ImageId==null
            ? row : throw new DocumentRuleException("Эту подпись нельзя снять.");
    }

    /// <summary>Проверка результата внутри транзакции. Не используется после исключения.</summary>
    public void ConfirmChange(DocumentSignatures next,int actor,int employeeFor,SignatureKind kind,int? removeId)
    {
        var before=History.Select(x=>x.Fact).Where(x=>x.Id>0).ToArray();
        var after=next.History.Select(x=>x.Fact).Where(x=>x.Id>0).ToArray();
        var added=after.Except(before).ToArray();
        var removed=before.Except(after).ToArray();
        if (removeId.HasValue ? removed.Length!=1 || removed[0].Id!=removeId || added.Length!=0 :
            removed.Length!=0 || added.Length!=1 || added[0].Actor!=actor ||
            added[0].EmployeeFor!=employeeFor || added[0].Kind!=kind)
            throw new DocumentRuleException("База не подтвердила изменение одной подписи.");
    }
}

/// <summary>Проверка последствий снятия завершающей подписи. Без известного договора действие закрыто.</summary>
public sealed record FinancialEffect(bool Complete,ImmutableArray<int> Transactions,bool AtomicRemovalAllowed)
{
    /// <summary>Для этой операции финансовая фаза не требуется.</summary>
    public static FinancialEffect None { get; } = new(true,[],false);

    /// <summary>Проверено полное отсутствие последствий или подтверждён единый транзакционный путь.</summary>
    public bool Safe => Complete && (Transactions.IsEmpty || AtomicRemovalAllowed);
}
