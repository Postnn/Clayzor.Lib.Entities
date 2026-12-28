using Clayzor.Lib.DALC;
using Dapper;
using System.Data;
using System.Text.RegularExpressions;

namespace Clayzor.Lib.Entities.BProjects;

/// <summary>Операции над доступной частью справочника и состоянием пользователя.</summary>
public class ProjectDirectory(DbManager people, DbManager users)
{
    private (int Actor, ProjectRights Rights)? _access;

    /// <summary>Актуальные права SQL. Одного UPDATE недостаточно для закрытия.</summary>
    public virtual async Task<ProjectRights> Rights(int actor, CancellationToken ct)
    {
        if (actor <= 0) throw new UnauthorizedAccessException();
        _access = null;
        var grants = await TablePermissions.ReadAsync(people,"dbo.БизнесПроекты",ct,"dbo.vwБизнесПроекты");
        var rights = new ProjectRights
        {
            Browse=grants.CanBrowse, Inspect=grants.CanSelect, Create=grants.CanInsert && grants.CanSelect,
            Edit=grants.CanUpdate && grants.CanSelect, Close=grants.CanDelete && grants.CanUpdate && grants.CanSelect
        };
        if (!rights.Browse) throw new UnauthorizedAccessException("Нет доступа к справочнику бизнес-проектов.");
        _access = (actor,rights);
        return rights;
    }

    /// <summary>Серверный фильтр ClayTree, без произвольного SQL из HTTP.</summary>
    public virtual async Task<BusinessProject[]> Read(int actor, ProjectArea area, ProjectRead mode,
        CancellationToken ct, int id = 0, int[]? ids = null, string? phrase = null, bool starts = false,
        Func<DynamicParameters,string?>? treeFilter = null)
    {
        if (ids?.Length > 1000 || area.Roots.Length + area.Organisations.Length + (ids?.Length ?? 0) > 2000)
            throw new FormatException("Слишком много кодов.");
        if (mode is ProjectRead.Selected or ProjectRead.Path && ids is not { Length: > 0 }) return [];
        var rights = _access is { } cache && cache.Actor==actor ? cache.Rights : await Rights(actor,ct);
        var args = new DynamicParameters(new
        {
            Actor = actor, Id = id, Ids = ids ?? [], RootIds = area.Roots, RootCount = area.Roots.Length,
            OrgIds = area.Organisations, OrgCount = area.Organisations.Length, area.All, Filter = area.Restricted,
            Phrase = phrase?.Trim(), Prefix = starts ? "" : "%"
        });
        var predicate = treeFilter?.Invoke(args);
        if (!string.IsNullOrWhiteSpace(phrase))
        {
            if (predicate == null) predicate = SQLQueries.ProjectQuick;
            else predicate = Regex.Replace(predicate, @"\[?QuickText\]?\s+LIKE\s+@p\d+(?:\s+ESCAPE\s+'.')?",
                SQLQueries.ProjectQuick, RegexOptions.IgnoreCase);
        }
        var rows = (await people.QueryRequiredAsync<BusinessProject>(
            SQLQueries.ReadProjects(mode, rights.Inspect, predicate),args,ct)).ToArray();
        if (mode is ProjectRead.Selected or ProjectRead.Path && !ids!.ToHashSet().SetEquals(rows.Where(x=>x.Match).Select(x=>x.Id)))
            throw new FormatException("Проект недоступен в текущей области.");
        return rows;
    }

    /// <summary>Проверяет исходную версию, родителя и список подтверждённых совпадений.</summary>
    public virtual async Task<int> Change(int actor, ProjectArea area, ProjectChange command, CancellationToken ct)
    {
        command.Validate(await Rights(actor,ct),area);
        var row = command.Original;
        var target = command.Target;
        var creating = command.Action is ProjectAction.Create or ProjectAction.Copy;
        var sorting = command.Action == ProjectAction.Sort;
        var parent = sorting ? row!.Parent : target?.Id;
        static string Xml(IEnumerable<int> ids) => string.Concat(ids.Select(x => $"<p id='{x}'/>"));
        ct.ThrowIfCancellationRequested();
        var result = await people.ExecuteWriteScalarAsync<int>(SQLQueries.ChangeProject(command.Action),new
        {
            Actor=actor, RootIds=area.Roots, RootCount=area.Roots.Length, Id=row?.Id ?? 0,
            Original=row?.Name, L=row?.L, R=row?.R, Stamp=row?.Stamp, OldParent=row?.Parent,
            DropId=command.DropTarget?.Id, DropL=command.DropTarget?.L, DropR=command.DropTarget?.R,
            DropStamp=command.DropTarget?.Stamp, command.After,
            Target=target?.Id, TargetL=target?.L, TargetR=target?.R, TargetStamp=target?.Stamp,
            Parent=parent, ChangingParent=creating || command.Action != ProjectAction.Close && row?.Parent != parent,
            Name=command.Name.Trim(), CheckName=creating || command.Action==ProjectAction.Edit && command.Name.Trim()!=row?.Name,
            Creating=creating, Closing=command.Action==ProjectAction.Close, Sorting=sorting,
            BranchXml=Xml((command.Branch ?? []).Select(x=>x.Id)), Confirmed=Xml(command.Duplicates ?? [])
        });
        return result>0 ? result : throw new InvalidOperationException("Не получен код проекта.");
    }

    /// <summary>Читает полный счётчик поиска V4.</summary>
    public async Task<int[]> SearchSoap(int actor,string text,CancellationToken ct)
    {
        await Rights(actor,ct);
        return (await people.QueryRequiredAsync<int>(SQLQueries.ProjectSoapSearch,new { Actor=actor,Text=text },ct)).ToArray();
    }

    /// <summary>Состояние jsTree по сотруднику и клиенту.</summary>
    public async Task<string?> State(int actor, int clid, CancellationToken ct) =>
        (await users.QueryRequiredAsync<string>(SQLQueries.ProjectStateRead,new { Actor=actor,Clid=clid },ct)).FirstOrDefault();

    /// <summary>Сохраняет только разрешённый параметр в DS_user.</summary>
    public Task SaveState(int actor,int clid,string value) =>
        users.ExecuteAsync(SQLQueries.ProjectStateSave,new { Actor=actor,Clid=clid,Value=value },CommandType.Text);
}
