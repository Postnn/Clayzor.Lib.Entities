using System.Data;
using System.Security;
using System.Text.RegularExpressions;
using Clayzor.Lib.DALC;
using Dapper;

namespace Clayzor.Lib.Entities.BudgetLines;

/// <summary>Чтение и атомарные операции справочника статей бюджета на подключении DS_doc.</summary>
public class BudgetLineDirectory(DbManager documents, DbManager users)
{
    private (int Actor, BudgetLineRights Rights)? _access;

    /// <summary>Возвращает свежий снимок разрешений SQL; неизвестные права запрещают изменение.</summary>
    public virtual async Task<BudgetLineRights> Rights(int actor, CancellationToken ct)
    {
        if (actor <= 0) throw new UnauthorizedAccessException();
        _access = null;
        var grants = await TablePermissions.ReadAsync(documents, "dbo.vwСтатьиБюджета", ct);
        var rights = new BudgetLineRights
        {
            Browse = grants.CanBrowse, Inspect = grants.CanSelect, Create = grants.CanInsert && grants.CanSelect,
            Edit = grants.CanUpdate && grants.CanSelect, Delete = grants.CanDelete && grants.CanSelect
        };
        if (!rights.Browse) throw new UnauthorizedAccessException("Нет доступа к справочнику статей бюджета.");
        _access = (actor, rights);
        return rights;
    }

    /// <summary>Читает уровень, путь или выборку строго внутри подтверждённой области.</summary>
    public virtual async Task<BudgetLine[]> Read(int actor, int? rootId, BudgetLineRead mode,
        CancellationToken ct, int id = 0, int[]? ids = null, string? phrase = null, bool starts = false,
        Func<DynamicParameters, string?>? treeFilter = null)
    {
        if (ids?.Length > 1000) throw new FormatException("Слишком много кодов статей.");
        if (mode is BudgetLineRead.Selected or BudgetLineRead.Path && ids is not { Length: > 0 }) return [];
        var rights = _access is { } cache && cache.Actor == actor ? cache.Rights : await Rights(actor, ct);
        var args = new DynamicParameters(new
        {
            Actor = actor, RootId = rootId ?? 0, Id = id, Ids = ids ?? [],
            Phrase = phrase?.Trim(), Prefix = starts ? "" : "%"
        });
        var predicate = treeFilter?.Invoke(args);
        if (!string.IsNullOrWhiteSpace(phrase))
        {
            if (predicate == null) predicate = SQLQueries.BudgetLineQuick;
            else predicate = Regex.Replace(predicate, @"\[?QuickText\]?\s+LIKE\s+@p\d+(?:\s+ESCAPE\s+'.')?",
                SQLQueries.BudgetLineQuick, RegexOptions.IgnoreCase);
        }
        var rows = (await documents.QueryRequiredAsync<BudgetLine>(
            SQLQueries.ReadBudgetLines(mode, rights.Inspect, predicate), args, ct)).ToArray();
        if (mode is BudgetLineRead.Selected or BudgetLineRead.Path &&
            !ids!.ToHashSet().SetEquals(rows.Where(x => x.Match).Select(x => x.Id)))
            throw new FormatException("Статья недоступна в текущей области.");
        return rows;
    }

    /// <summary>Выполняет одну проверенную команду и возвращает код затронутой записи.</summary>
    public virtual async Task<int> Change(int actor, int? rootId, BudgetLineChange command, CancellationToken ct)
    {
        command.Validate(await Rights(actor, ct), rootId);
        var row = command.Original;
        var target = command.Target;
        var creating = command.Action is BudgetLineAction.Create or BudgetLineAction.Copy;
        var sorting = command.Action == BudgetLineAction.Reorder;
        var deleting = command.Action == BudgetLineAction.Delete;
        var parent = sorting || deleting || command.PreserveParent ? row!.Parent : target?.Id;
        ct.ThrowIfCancellationRequested();
        return await documents.ExecuteWriteScalarAsync<int>(SQLQueries.ChangeBudgetLine(command.Action), new
        {
            Actor = actor, RootId = rootId ?? 0, Id = row?.Id ?? 0,
            Original = row?.Name, L = row?.L, R = row?.R, Stamp = row?.ChangedAt, OldParent = row?.Parent,
            DropId = command.DropTarget?.Id, DropL = command.DropTarget?.L, DropR = command.DropTarget?.R,
            DropStamp = command.DropTarget?.ChangedAt, command.After,
            Target = target?.Id, TargetL = target?.L, TargetR = target?.R, TargetStamp = target?.ChangedAt,
            PositionL = command.PositionL ?? target?.L,
            Parent = parent, ChangingParent = creating || !sorting && !deleting && row?.Parent != parent,
            Name = command.Name.Trim(), CheckName = creating || command.Action == BudgetLineAction.Edit && command.Name.Trim() != row?.Name,
            Creating = creating, Sorting = sorting, Deleting = deleting, command.AppendAfterEnd,
            command.UseNextPosition
        });
    }

    /// <summary>Копирует снимок всех потомков в другой пустой настоящий корень одной транзакцией.</summary>
    public virtual async Task<int> CopyDescendants(int actor, BudgetLine source, BudgetLine target,
        IReadOnlyCollection<BudgetLine> snapshot, CancellationToken ct)
    {
        var rights = await Rights(actor, ct);
        if (!rights.Create || source.Parent != null || target.Parent != null || source.Id == target.Id ||
            source.R - source.L <= 1 || target.R - target.L != 1 || snapshot.Count == 0 ||
            !source.Same(snapshot.FirstOrDefault(x => x.Id == source.Id)) ||
            snapshot.Any(x => x.Id != source.Id && (x.L <= source.L || x.R >= source.R)))
            throw new FormatException("Повторно проверьте корни и состав копируемой ветви.");
        string Xml() => string.Concat(snapshot.Where(x => x.Id != source.Id).OrderBy(x => x.L).Select(x =>
            $"<n id='{x.Id}' p='{x.Parent}' l='{x.L}' name='{SecurityElement.Escape(x.Name)}'/>"));
        ct.ThrowIfCancellationRequested();
        return await documents.ExecuteWriteScalarAsync<int>(SQLQueries.CopyBudgetLineDescendants, new
        {
            Actor = actor, Source = source.Id, SourceL = source.L, SourceR = source.R,
            Target = target.Id, TargetL = target.L, TargetR = target.R, Snapshot = Xml()
        });
    }

    /// <summary>Вызывает штатную сортировку прямых детей независимо от наличия корней для копирования.</summary>
    public virtual async Task<int> SortChildren(int actor, BudgetLine root, CancellationToken ct)
    {
        var rights = await Rights(actor, ct);
        if (!rights.Edit || root.Parent != null || root.R - root.L <= 1)
            throw new FormatException("Сортировка доступна только для непустого корня.");
        ct.ThrowIfCancellationRequested();
        return await documents.ExecuteWriteScalarAsync<int>(SQLQueries.SortBudgetLineChildren, new
        {
            Actor = actor, root.Id, root.L, root.R, Stamp = root.ChangedAt
        });
    }

    /// <summary>Читает личное состояние BLineTreeTemplate из DS_user.</summary>
    public virtual async Task<string?> State(int actor, int clid, CancellationToken ct) =>
        (await users.QueryRequiredAsync<string>(SQLQueries.BudgetLineStateRead, new { Actor = actor, Clid = clid }, ct)).FirstOrDefault();

    /// <summary>Сохраняет личное состояние BLineTreeTemplate в DS_user.</summary>
    public virtual Task SaveState(int actor, int clid, string value) =>
        users.ExecuteAsync(SQLQueries.BudgetLineStateSave, new { Actor = actor, Clid = clid, Value = value }, CommandType.Text);
}
