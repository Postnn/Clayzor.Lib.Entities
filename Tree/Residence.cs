using Clayzor.Lib.DALC;
using Dapper;
using System.Xml.Linq;

namespace Clayzor.Lib.Entities.Tree;

/// <summary>Доступное место хранения в порядке обхода дерева.</summary>
public sealed class Residence
{
    /// <summary>Код места.</summary>
    public int Id { get; init; }
    /// <summary>Полное название.</summary>
    public string Name { get; init; } = "";
    /// <summary>Родитель в справочнике.</summary>
    public int? Parent { get; init; }
    /// <summary>Левая граница.</summary>
    public int L { get; init; }
    /// <summary>Правая граница.</summary>
    public int R { get; init; }
    /// <summary>Версия для обнаружения конкурирующего изменения.</summary>
    public DateTime Stamp { get; init; }
    /// <summary>Снимок для проверки перед отправкой.</summary>
    public BranchChoice Choice => new(Id, Name.Trim(), L, R);
}

/// <summary>Операции меню и перетаскивания.</summary>
public enum ResidenceAction
{
    /// <summary>Изменение названия.</summary>
    Rename,
    /// <summary>Дочернее место.</summary>
    Child,
    /// <summary>Копирование в ту же группу.</summary>
    Copy,
    /// <summary>Удаление листа.</summary>
    Delete,
    /// <summary>Смена родителя.</summary>
    Reparent,
    /// <summary>Сортировка соседей.</summary>
    Reorder
}

/// <summary>Чтение справочника и личных настроек из разных подключений.</summary>
public sealed class ResidenceData(DbManager people, DbManager users, int actor)
{
    /// <summary>Разрешения на исходную таблицу для редактора.</summary>
    public static Task<TablePermissions> PermissionsAsync(DbManager db, CancellationToken ct) =>
        TablePermissions.ReadAsync(db, "dbo.МестаХранения", ct);

    /// <summary>Оценивает нужное право отдельно для каждой операции.</summary>
    public static bool Allows(TablePermissions access, ResidenceAction action) => action switch
    {
        ResidenceAction.Child or ResidenceAction.Copy => access.CanInsert,
        ResidenceAction.Delete => access.CanDelete,
        ResidenceAction.Reparent or ResidenceAction.Reorder or ResidenceAction.Rename => access.CanUpdate,
        _ => false
    };

    /// <summary>Запрещает недопустимые перемещения независимо от UI.</summary>
    public static bool CanMove(Residence row, Residence? target, bool sort) =>
        row.Parent > 0 && target != null && target.Id != row.Id && (target.L < row.L || target.L > row.R) &&
        (sort ? row.Parent == target.Parent : row.Parent != target.Id);

    /// <summary>Применяет одну команду к исходной версии. SQL проверяет права и ограничения.</summary>
    public async Task<int> ChangeAsync(ResidenceAction action, Residence row, Residence? target, string name,
        CancellationToken ct)
    {
        if (actor <= 0 || row.Id <= 0) throw new InvalidOperationException("Не определён контекст.");
        if (action is ResidenceAction.Reorder or ResidenceAction.Reparent &&
            !CanMove(row, target, action == ResidenceAction.Reorder))
            throw new FormatException("Недопустимое перемещение.");
        if (action is ResidenceAction.Delete or ResidenceAction.Copy && row.Parent is not > 0)
            throw new FormatException("Недоступно для корня.");
        if (action is ResidenceAction.Child or ResidenceAction.Copy or ResidenceAction.Rename)
        {
            name = name.Trim();
            if (name.Length is 0 or > 100) throw new FormatException("Введите название длиной до 100 символов.");
        }
        else name = row.Name;
        var destination = action switch
        {
            ResidenceAction.Reparent => target!.Id,
            ResidenceAction.Child => row.Id,
            _ => row.Parent
        };
        ct.ThrowIfCancellationRequested();
        if (!Allows(await PermissionsAsync(people,ct),action))
            throw new FormatException("Недостаточно прав для изменения места хранения.");
        var result = await people.ExecuteWriteScalarAsync<int>(SQLQueries.ResidenceChange(action), new
        {
            Actor = actor, row.Id, row.L, row.R, row.Parent, row.Stamp, OldName = row.Name, Name = name,
            Target = target?.Id, TargetL = target?.L, TargetR = target?.R, TargetStamp = target?.Stamp,
            Destination = destination, Sorting = action == ResidenceAction.Reorder, Deleting = action == ResidenceAction.Delete
        });
        if (result <= 0) throw new InvalidOperationException("Проверьте результат изменения.");
        return result;
    }

    /// <summary>Один снимок для построения уровней и проверки выбора.</summary>
    public async Task<Residence[]> ReadAsync(CancellationToken ct) =>
        (await people.QueryRequiredAsync<Residence>(SQLQueries.ResidenceTree + " ORDER BY L", new { Actor = actor }, ct)).ToArray();

    /// <summary>Совпадения по серверному условию ClayTree.</summary>
    public Task<IEnumerable<int>> MatchesAsync(string predicate, DynamicParameters parameters, CancellationToken ct)
    {
        var args = new DynamicParameters(parameters);
        args.Add("Actor", actor);
        return people.QueryRequiredAsync<int>(SQLQueries.ResidenceMatches(predicate), args, ct);
    }

    /// <summary>Настройка текущего CLID либо общая.</summary>
    public async Task<string?> TemplateAsync(int clid, CancellationToken ct) =>
        (await users.QueryRequiredAsync<string>(SQLQueries.ResidenceTemplate, new { Clid = clid, Actor = actor }, ct)).FirstOrDefault();

    /// <summary>Сохраняет только раскрытие ветвей.</summary>
    public Task SaveAsync(int clid, string value) =>
        users.ExecuteAsync(SQLQueries.SaveResidenceTemplate, new { Clid = clid, Value = value, Actor = actor }, System.Data.CommandType.Text);

    /// <summary>Полный путь по правилам справочника.</summary>
    public async Task<string> CaptionAsync(int id, CancellationToken ct) =>
        (await people.QueryRequiredAsync<string>(SQLQueries.ResidenceCaption, new { Id = id, Actor = actor }, ct)).FirstOrDefault() ?? "";

    /// <summary>Повтор без фильтра нужен только старому SOAP-клиенту.</summary>
    public async Task<string> SearchAsync(string text, string parameters, CancellationToken ct)
    {
        var pattern = (await users.QueryRequiredAsync<string>(SQLQueries.ResidencePattern, new { Text = text }, ct)).Single();
        async Task<Residence[]> Find(string mask) =>
            (await people.QueryRequiredAsync<Residence>(SQLQueries.ResidenceSearch, new { Pattern = mask, Actor = actor }, ct)).ToArray();
        var rows = await Find(pattern);
        if (rows.Length == 0 && text.Length != 0) rows = await Find("%");
        return Xml(rows, text, parameters);
    }

    /// <summary>Внутренняя строка XML без повторного экранирования.</summary>
    public static string Xml(IEnumerable<Residence> rows, string text, string parameters) =>
        new XElement("SearchResult", new XAttribute("count", 25), new XAttribute("searchText", text),
            new XAttribute("searchParams", parameters), new XAttribute("showColumnNames", false),
            new XAttribute("showAdvancedSearchRow", false),
            new XElement("Column", new XAttribute("name", "Name"), new XAttribute("caption", "МестаХранения")),
            rows.Take(25).Select(row => new XElement("Row", new XAttribute("ID", row.Id), new XAttribute("Name", row.Name))))
            .ToString(SaveOptions.DisableFormatting);
}
