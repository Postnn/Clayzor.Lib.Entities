using System.ComponentModel.DataAnnotations.Schema;
using Clayzor.Lib.Entities.Tree;

namespace Clayzor.Lib.Entities.BProjects;

/// <summary>Один доступный проект и его положение на момент чтения.</summary>
public sealed record BusinessProject
{
    /// <summary>Код проекта, ноль зарезервирован для контейнера дерева.</summary>
    [Column(ColumnNames.Id)] public int Id { get; init; }
    /// <summary>Полное название проекта.</summary>
    [Column(ColumnNames.Name)] public string Name { get; init; } = "";
    /// <summary>Действительный код родителя.</summary>
    public int? Parent { get; init; }
    /// <summary>Левая граница ветви.</summary>
    public int L { get; init; }
    /// <summary>Правая граница ветви.</summary>
    public int R { get; init; }
    /// <summary>Автор изменения при доступном аудите.</summary>
    [Column(ColumnNames.ChangedBy)] public int? ChangedBy { get; init; }
    /// <summary>Метка времени при доступном аудите.</summary>
    [Column(ColumnNames.Stamp)] public DateTime? Stamp { get; init; }
    /// <summary>Родитель в доступной области.</summary>
    public int? VisibleParent { get; init; }
    /// <summary>Ветка содержит доступные узлы.</summary>
    public bool HasChildren { get; init; }
    /// <summary>Совпадение, а не только путь.</summary>
    public bool Match { get; init; }
    /// <summary>Количество до отсечения выдачи.</summary>
    public int Total { get; init; }
    /// <summary>Снимок выбора для проверки при подтверждении.</summary>
    public BranchChoice Choice => new(Id,Name,L,R);
    /// <summary>Сравнение с версией из другого чтения.</summary>
    public bool Same(BusinessProject? other) => other != null && Choice == other.Choice &&
        Parent == other.Parent && Stamp == other.Stamp;
}

/// <summary>Права подключения и справочника.</summary>
public sealed class ProjectRights
{
    /// <summary>Чтение представления.</summary>
    public bool Browse { get; init; }
    /// <summary>Доступ к исходным данным и аудиту.</summary>
    public bool Inspect { get; init; }
    /// <summary>Добавление.</summary>
    public bool Create { get; init; }
    /// <summary>Правка и перенос.</summary>
    public bool Edit { get; init; }
    /// <summary>Закрытие требует одновременно DELETE и UPDATE.</summary>
    public bool Close { get; init; }
}

/// <summary>Границы запроса. Для активного пустого списка организаций нужны проекты без организаций.</summary>
public sealed record ProjectArea(int[] Roots, int[] Organisations, bool All = false, bool Filter = false)
{
    /// <summary>Наличие ограничения по организациям.</summary>
    public bool Restricted => Filter || Organisations.Length > 0;
    /// <summary>Неограниченный просмотр справочника.</summary>
    public static ProjectArea Full => new([],[]);
}

/// <summary>Запрос одного уровня, путей или результатов.</summary>
public enum ProjectRead
{
    /// <summary>Уровень.</summary>
    Level,
    /// <summary>Проверка выбранных кодов.</summary>
    Selected,
    /// <summary>Доступные предки с узлом.</summary>
    Path,
    /// <summary>Первые совпадения с путями.</summary>
    Filter,
    /// <summary>Поддерево для проверки закрытия.</summary>
    Branch,
    /// <summary>Похожие проекты с путями без ограничения UI.</summary>
    Similar,
    /// <summary>Восстановление открытых уровней из jsTree.</summary>
    Reopen,
    /// <summary>Подходящие родители.</summary>
    Parents
}

/// <summary>Вариант изменения проекта.</summary>
public enum ProjectAction
{
    /// <summary>Сохранение существующего проекта.</summary>
    Edit,
    /// <summary>Создание.</summary>
    Create,
    /// <summary>Новый проект с заполненными полями.</summary>
    Copy,
    /// <summary>Сортировка соседей.</summary>
    Sort,
    /// <summary>Переподчинение.</summary>
    Move,
    /// <summary>Логическое закрытие ветви.</summary>
    Close
}

/// <summary>Проверенный исходный снимок, целевая позиция и подтверждённые потомки.</summary>
public sealed record ProjectChange(ProjectAction Action, BusinessProject? Original, BusinessProject? Target,
    string Name, BusinessProject[]? Branch = null, int[]? Duplicates = null)
{
    /// <summary>Строка, над которой отпущена мышь, не всегда совпадает с опорным соседом.</summary>
    public BusinessProject? DropTarget { get; init; }
    /// <summary>Вставка после исходной цели.</summary>
    public bool After { get; init; }

    /// <summary>Проверяет команду до транзакции. SQL повторно проверяет снимок.</summary>
    public void Validate(ProjectRights rights, ProjectArea area)
    {
        if (!rights.Browse || !rights.Inspect || area.Restricted || Action switch
        {
            ProjectAction.Copy or ProjectAction.Create => !rights.Create,
            ProjectAction.Close => !rights.Close || !rights.Edit,
            ProjectAction.Edit or ProjectAction.Sort or ProjectAction.Move => !rights.Edit,
            _ => true
        }) throw new UnauthorizedAccessException("Операция недоступна.");
        if (Action != ProjectAction.Create && Original is not { Id: > 0 } ||
            Target is { Id: <= 0 } || Action == ProjectAction.Create && Original != null)
            throw new FormatException("Не определён проект.");
        if (Action == ProjectAction.Close)
        {
            if (Branch is not { Length: > 0 } || !Original!.Same(Branch[0]) ||
                Branch.Any(x => x.L < Original.L || x.R > Original.R))
                throw new FormatException("Нужно повторно проверить состав ветви.");
            return;
        }
        if (Name.Trim().Length is 0 or > 50) throw new FormatException("Введите название длиной до 50 символов.");
        if (area.Roots.Length != 0 && Target == null &&
            !(Action == ProjectAction.Edit && Original?.Parent == null))
            throw new FormatException("Верхний уровень вне выбранной области.");
        if (Action == ProjectAction.Sort && (Target == null || Original!.Parent != Target.Parent))
            throw new FormatException("Для перестановки нужны соседи.");
        if (Action is ProjectAction.Edit or ProjectAction.Move or ProjectAction.Sort && Target != null &&
            Target.L >= Original!.L && Target.L <= Original.R)
            throw new FormatException("Нельзя переместить проект в свою ветвь.");
        if (Action == ProjectAction.Move && Original!.Parent == Target?.Id)
            throw new FormatException("Проект уже находится в этой ветви.");
    }
}
