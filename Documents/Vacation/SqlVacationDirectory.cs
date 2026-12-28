namespace Clayzor.Lib.Entities.Documents.Vacation;

/// <summary>Специализация справочников заявления без изменения прежних фильтров Users и Persons.</summary>
public sealed class SqlVacationDirectory(DocumentSources sources) : IVacationDirectory
{
    private sealed class Facts
    {
        public bool WorkerValid { get; set; }
        public bool CompanyValid { get; set; }
        public bool DirectorValid { get; set; }
        public bool FirstSignature { get; set; }
    }

    private sealed class Names
    {
        public string? Company { get; set; }
        public string? Director { get; set; }
        public string? DirectorPost { get; set; }
        public string? EmployeePost { get; set; }
        public int? SupervisorPerson { get; set; }
        public string? Supervisor { get; set; }
        public string? SupervisorPost { get; set; }
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<VacationOption>> FindAsync(VacationFilter filter,string text,int limit,int? id,CancellationToken ct)
    {
        if (id is <=0 || limit is <1 or >101 || text.Length>300 || filter.Historical && id==null)
            throw new DocumentRuleException("Проверьте параметры выбора.");
        var user=await sources.Actor.CurrentAsync(ct);
        var manager=filter.Lookup==VacationLookup.Director;
        var (db,sql)=filter.Lookup switch
        {
            VacationLookup.Worker or VacationLookup.Deputy => (sources.Users,SQLQueries.VacationWorkers),
            VacationLookup.Company or VacationLookup.Director => (sources.Persons,SQLQueries.VacationPersons),
            VacationLookup.Kind => (sources.Resources,SQLQueries.VacationKinds),
            _ => throw new DocumentRuleException("Неизвестный справочник.")
        };
        var rows=await db.QueryRequiredAsync<VacationOption>(sql,new
        {
            Actor=user.Id,Ru=user.PrefersRussian,Id=id,Limit=limit,Search=text.Trim(),
            filter.Historical,Deputy=filter.Lookup==VacationLookup.Deputy,Company=filter.Organisation,
            PersonType=manager?2:1,Date=filter.Date.ToDateTime(TimeOnly.MinValue),Manager=manager,
            Link=manager?filter.Organisation:filter.Person??filter.Director,
            Employment=(int)ТипыСвязейЛиц.Место_работы_Работник,AllowMaternity=filter.Sex=="Ж",
            Maternity=(int)ВидыОтпуска.Отпуск_по_беременности_и_родам
        },ct);
        return rows.ToArray();
    }

    /// <inheritdoc/>
    public async Task<VacationChecks> CheckAsync(VacationBody body,DateOnly date,CancellationToken ct)
    {
        var user=await sources.Actor.CurrentAsync(ct);
        var args=new { Actor=user.Id,Employee=body.EmployeeId,Person=body.PersonId,
            Company=body.OrganisationId,Director=body.DirectorId,Date=date.ToDateTime(TimeOnly.MinValue) };
        var staff=(await sources.Users.QueryRequiredAsync<int>(SQLQueries.VacationStaff,args,ct)).Single();
        var facts=(await sources.Persons.QueryRequiredAsync<Facts>(SQLQueries.VacationChecks,args,ct)).SingleOrDefault()
            ?? throw new DocumentRuleException("Контекст проверки лиц не подтверждён.");
        return new(facts.WorkerValid,facts.CompanyValid,facts.DirectorValid,facts.FirstSignature,staff>0);
    }

    /// <inheritdoc/>
    public async Task<VacationPrintNames> PrintNamesAsync(VacationBody body,DateOnly date,CancellationToken ct)
    {
        var user=await sources.Actor.CurrentAsync(ct);
        var args=new { Actor=user.Id,Employee=body.EmployeeId,Company=body.OrganisationId,
            Director=body.DirectorId,Date=date.ToDateTime(TimeOnly.MinValue) };
        var posts=(await sources.Users.QueryRequiredAsync<Names>(SQLQueries.VacationPrintPosts,args,ct)).Single();
        var names=(await sources.Persons.QueryRequiredAsync<Names>(SQLQueries.VacationPrintNames,args,ct)).Single();
        return new(names.Company??"",names.Director??"",names.DirectorPost??"",posts.EmployeePost??"",
            posts.SupervisorPerson,posts.Supervisor,posts.SupervisorPost);
    }
}
