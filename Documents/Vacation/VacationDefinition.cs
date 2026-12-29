using Clayzor.Lib.Entities.Inventory;

namespace Clayzor.Lib.Entities.Documents.Vacation;

/// <summary>ПоляДокументов.КодПоляДокумента, тип 2353.</summary>
public enum ПоляДокументов
{
    /// <summary>От работника.</summary>
    От_работника=1277,
    /// <summary>Организация.</summary>
    Организация=1275,
    /// <summary>Руководителю организации.</summary>
    Руководителю_организации=1276,
    /// <summary>Вид отпуска.</summary>
    Вид_отпуска=1280,
    /// <summary>Первый день отпуска.</summary>
    Первый_день_отпуска=1278,
    /// <summary>Продолжительность.</summary>
    Продолжительность=1442,
    /// <summary>Последний день отпуска.</summary>
    Последний_день_отпуска=1279,
    /// <summary>Лицо сотрудника.</summary>
    Лицо_сотрудника=1479
}

/// <summary>ВидыОтпуска.КодВидаОтпуска, ограничение доступности из V4.</summary>
public enum ВидыОтпуска
{
    /// <summary>Отпуск по беременности и родам.</summary>
    Отпуск_по_беременности_и_родам=4
}

/// <summary>ТипыПолей.КодТипаПоля — смысл логического значения.</summary>
internal enum ТипыПолей
{
    Дата=5,
    Число_целое=7,
    Выбор_из_фиксированного_списка_значений=10,
    Выбор_сотрудника=31,
    Выбор_лица=32
}

/// <summary>Восемь реквизитов электронной формы. Последний день включён в отпуск.</summary>
public sealed record VacationBody(int? EmployeeId=null,int? PersonId=null,int? OrganisationId=null,int? DirectorId=null,
    int? KindId=null,DateOnly? First=null,int? Days=null,DateOnly? Last=null);

/// <summary>Паспорт заявления. Код и имя колонки сверяются с сервером перед использованием.</summary>
public static class VacationDefinition
{
    /// <summary>Идентификатор типа из таблицы ТипыДокументов.</summary>
    public static int Code => (int)ТипыДокументов.Заявление_на_отпуск;

    /// <summary>Сопоставление на чтение и запись. Лицо сотрудника не является кодом работника.</summary>
    public static DocumentDefinition<VacationBody> Create()
    {
        static DocumentField<VacationBody> Field<T>(ПоляДокументов id,string column,ТипыПолей kind,
            Func<VacationBody,T> read,Func<VacationBody,T,VacationBody> write) =>
            DocumentField<VacationBody>.Bind((int)id,column,(int)kind,read,write,id!=ПоляДокументов.Лицо_сотрудника,
                review:id!=ПоляДокументов.Лицо_сотрудника);

        return new(new DocumentMap<VacationBody>(Code,()=>new(),
            Field(ПоляДокументов.От_работника,"КодСотрудника1",ТипыПолей.Выбор_сотрудника,x=>x.EmployeeId,(x,v)=>x with { EmployeeId=v }),
            Field(ПоляДокументов.Организация,"КодЛица1",ТипыПолей.Выбор_лица,x=>x.OrganisationId,(x,v)=>x with { OrganisationId=v }),
            Field(ПоляДокументов.Руководителю_организации,"КодЛица2",ТипыПолей.Выбор_лица,x=>x.DirectorId,(x,v)=>x with { DirectorId=v }),
            Field(ПоляДокументов.Вид_отпуска,"Int1",ТипыПолей.Выбор_из_фиксированного_списка_значений,x=>x.KindId,(x,v)=>x with { KindId=v }),
            Field(ПоляДокументов.Первый_день_отпуска,"Дата2",ТипыПолей.Дата,x=>x.First,(x,v)=>x with { First=v }),
            Field(ПоляДокументов.Продолжительность,"Int2",ТипыПолей.Число_целое,x=>x.Days,(x,v)=>x with { Days=v }),
            Field(ПоляДокументов.Последний_день_отпуска,"Дата3",ТипыПолей.Дата,x=>x.Last,(x,v)=>x with { Last=v }),
            Field(ПоляДокументов.Лицо_сотрудника,"КодЛица3",ТипыПолей.Выбор_лица,x=>x.PersonId,(x,v)=>x with { PersonId=v })))
        { Check=Validate };
    }

    private static IEnumerable<DocumentIssue> Validate(DocumentContent<VacationBody> input)
    {
        var b=input.Body;
        if (b.Days is <1 or >1095) yield return new(nameof(b.Days),"Укажите от 1 до 1095 дней.");
        if (b.First>b.Last) yield return new(nameof(b.Last),"Дата конца отпуска должна быть не меньше даты начала отпуска.");
        foreach (var (field,value) in new[]{ (nameof(b.EmployeeId),b.EmployeeId),(nameof(b.PersonId),b.PersonId),
            (nameof(b.OrganisationId),b.OrganisationId),(nameof(b.DirectorId),b.DirectorId),(nameof(b.KindId),b.KindId) })
            if (value is <=0) yield return new(field,"Недопустимый код.");
    }

    /// <summary>Подстановка зависит от наличия физлица и именно нулевого состояния.</summary>
    public static bool Group(int? personId,int status) => personId==null && status==0;

    /// <summary>Учитывает отсутствие пола или сотрудника.</summary>
    public static bool CanUseKind(int id,string? sex) => id!=(int)ВидыОтпуска.Отпуск_по_беременности_и_родам || sex=="Ж";

    /// <summary>Краткое имя вида в архиве. Примечание используется отдельно только для полного названия.</summary>
    public static string Describe(string? employee,string? kind,VacationBody body)
    {
        var text=string.IsNullOrWhiteSpace(kind)?"":kind.Trim().TrimEnd('.')+".";
        var period=body.First==null && body.Last==null ? "" : $"{body.First:dd.MM.yyyy} - {body.Last:dd.MM.yyyy}";
        return $"{employee} {text} {period}".Trim();
    }

    /// <summary>Полный текст вида при поиске и для черновых замещений.</summary>
    public static string KindCaption(bool ru,string name,string latin,string? note) =>
        !ru ? latin : string.IsNullOrWhiteSpace(note)?name:$"{name} [{note}]";

    /// <summary>Регион по выбранной организации, без подмены отказа чтения.</summary>
    public static int Region(VacationOption? company) => company?.RegionId is >0 and int id
        ? id : (int)Территории.Российская_Федерация;
}

/// <summary>Вид серверной выборки. В цветовых и текстовых настройках контролов логики фильтра нет.</summary>
public enum VacationLookup
{
    /// <summary>Заявитель.</summary>
    Worker,
    /// <summary>Работодатель.</summary>
    Company,
    /// <summary>Физлицо с первой подписью.</summary>
    Director,
    /// <summary>Справочник отпусков.</summary>
    Kind,
    /// <summary>Заместитель с действующим логином.</summary>
    Deputy
}

/// <summary>Параметры, построенные на сервере для одной версии выбора.</summary>
public sealed record VacationFilter(VacationLookup Lookup,DateOnly Date,int? Organisation=null,int? Person=null,
    int? Director=null,string? Sex=null,bool Historical=false);

/// <summary>Отображаемая строка одного из справочников.</summary>
public sealed record VacationOption
{
    /// <summary>ПК в пространстве кодов соответствующего справочника.</summary>
    public int Id { get; init; }
    /// <summary>Полная подпись для формы.</summary>
    public string Name { get; init; }="";
    /// <summary>Краткая подпись для описания.</summary>
    public string ShortName { get; init; }="";
    /// <summary>Физическое лицо сотрудника.</summary>
    public int? PersonId { get; init; }
    /// <summary>Состояние сотрудника.</summary>
    public int Status { get; init; }
    /// <summary>Пол заявителя.</summary>
    public string? Sex { get; init; }
    /// <summary>Код территории организации.</summary>
    public int? RegionId { get; init; }
    /// <summary>Ровно одна основная должность.</summary>
    public int? EmployerId { get; init; }
    /// <summary>Группа посменной работы.</summary>
    public bool Group => VacationDefinition.Group(PersonId,Status);
}

/// <summary>Независимые сведения о действительности лиц и штате на дату документа.</summary>
public sealed record VacationChecks(bool WorkerValid,bool CompanyValid,bool DirectorValid,bool FirstSignature,bool Staff);

/// <summary>Предметные источники выбора и проверки. Входной лимит включает контрольную строку.</summary>
public interface IVacationDirectory
{
    /// <summary>Поиск в заданном контексте или разрешение конкретного ID.</summary>
    Task<IReadOnlyList<VacationOption>> FindAsync(VacationFilter filter,string text,int limit,int? id,CancellationToken ct);
    /// <summary>Серверные проверки текущих лиц и штата.</summary>
    Task<VacationChecks> CheckAsync(VacationBody body,DateOnly date,CancellationToken ct);
    /// <summary>Данные по должностям и карточкам для отдельного бланка заявления.</summary>
    Task<VacationPrintNames> PrintNamesAsync(VacationBody body,DateOnly date,CancellationToken ct);
}

/// <summary>Печатная проекция. Должность непосредственного руководителя берётся отдельно от работодателя.</summary>
public sealed record VacationPrintNames(string Company,string Director,string DirectorPost,string EmployeePost,
    int? SupervisorPerson,string? Supervisor,string? SupervisorPost)
{
    /// <summary>ФИО и должность согласующего только при реальном отличии физлица.</summary>
    public string Approval(int? directorId) =>
        directorId is >0 && SupervisorPerson is >0 && SupervisorPerson!=directorId && !string.IsNullOrWhiteSpace(SupervisorPost) &&
        !string.IsNullOrWhiteSpace(Supervisor) ? $"{SupervisorPost} {Supervisor}" : "";
}
