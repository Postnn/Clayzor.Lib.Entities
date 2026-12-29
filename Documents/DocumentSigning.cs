using System.Collections.Immutable;

namespace Clayzor.Lib.Entities.Documents;

/// <summary>Факты для дополнительного ограничения типа. При снятии Actor — тот, кто снимает подпись.</summary>
public sealed record DocumentSigning<T>(int DocumentId,DocumentContent<T> Content,DocumentSignatures History,
    int Actor,int EmployeeFor,SignatureKind Kind,DocumentIntent Operation,DocumentSignature? Removal) where T:class;

/// <summary>Разрешённые варианты, необходимость явного выбора и единая причина отказа.</summary>
public sealed record SignatureDecision(ImmutableArray<SigningPerson> Candidates,bool Choose,string? Denial)
{
    /// <summary>Выбор представляемого может оставаться обязательным при доступной команде.</summary>
    public bool Allowed => Denial==null;

    internal static SignatureDecision Denied(string reason) => new([],false,reason);

    internal void Require()
    {
        if (Denial is {} reason) throw new DocumentRuleException(reason);
    }
}

/// <summary>Общий допуск и предметные ограничения для подписей.</summary>
public sealed partial class DocumentDefinition<T> where T:class
{
    /// <summary>Сужает общий допуск добавления или снятия с учётом конкретной пары сотрудников и истории.</summary>
    public Func<DocumentSigning<T>,string?>? RestrictSignature { get; init; }

    /// <summary>Решение на одном подтверждённом снимке. Перед DML применяется повторно к свежим фактам.</summary>
    public SignatureDecision Decide(DocumentSnapshot<T> source,DocumentContent<T> content,
        SignatureKind kind,int? employeeFor=null,int? removeId=null)
    {
        if (source.Type.Code!=Map.Type || source.Actor<=0 || !Enum.IsDefined(kind))
            return SignatureDecision.Denied("Не подтверждены документ, сотрудник или вид подписи.");
        if (removeId is int id)
        {
            var row=source.Signs.History.SingleOrDefault(x=>x.Fact.Id==id);
            if (!source.HasForm || !source.Rights.Sign || id<=0 || row is not { Removable:true } ||
                row.Fact.DocumentId!=source.Id || row.Fact.ImageId!=null || row.Fact.Kind!=kind ||
                row.Fact.Actor<=0 || row.Fact.EmployeeFor<=0 || employeeFor!=row.Fact.EmployeeFor)
                return SignatureDecision.Denied("Эту подпись нельзя снять.");
            return new([],false,RestrictSignature?.Invoke(new(source.Id,content,source.Signs,source.Actor,
                row.Fact.EmployeeFor,kind,DocumentIntent.Revoke,row)));
        }
        // До первого commit нет ни кода карточки, ни выхода процедуры. Предлагается только сохранение с продолжением.
        if (source.Id==0 ? !source.Rights.Create || employeeFor.HasValue :
            !source.HasForm || !source.Rights.Sign || !source.Signs.Allows(kind))
            return SignatureDecision.Denied(kind==SignatureKind.Final ? "Нет допуска к завершению." : "Нет допуска к подписи.");
        if (RestrictSign?.Invoke(content,kind) is {} problem) return SignatureDecision.Denied(problem);
        if (source.Id==0) return new([],false,null);
        var operation=kind==SignatureKind.Final ? DocumentIntent.Finish : DocumentIntent.Sign;
        string? reason=null;
        var allowed=ImmutableArray.CreateBuilder<SigningPerson>();
        foreach (var person in source.Signs.Representatives)
        {
            if (employeeFor.HasValue && employeeFor!=person.Id) continue;
            var denied=RestrictSignature?.Invoke(new(source.Id,content,source.Signs,source.Actor,person.Id,kind,operation,null));
            if (denied==null) allowed.Add(person);
            else reason??=denied;
        }
        if (allowed.Count==0)
            return SignatureDecision.Denied(reason??"Не подтверждено представительство.");
        return new(allowed.ToImmutable(),!employeeFor.HasValue && (allowed.Count!=1 || allowed[0].Id!=source.Actor),null);
    }
}
