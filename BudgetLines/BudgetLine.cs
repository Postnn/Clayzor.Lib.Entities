using System.ComponentModel.DataAnnotations.Schema;
using Clayzor.Lib.Entities.Tree;

namespace Clayzor.Lib.Entities.BudgetLines;

/// <summary>Статья бюджета и её положение в nested-set дереве на момент чтения.</summary>
public sealed record BudgetLine
{
    /// <summary>Код статьи бюджета.</summary>
    [Column(ColumnNames.Id)] public int Id { get; init; }
    /// <summary>Полное название статьи.</summary>
    [Column(ColumnNames.Name)] public string Name { get; init; } = "";
    /// <summary>Код родителя; NULL обозначает настоящий корень.</summary>
    public int? Parent { get; init; }
    /// <summary>Левая граница ветви.</summary>
    public int L { get; init; }
    /// <summary>Правая граница ветви.</summary>
    public int R { get; init; }
    /// <summary>Код сотрудника, изменившего запись.</summary>
    [Column(ColumnNames.ChangedBy)] public int? ChangedBy { get; init; }
    /// <summary>Метка последнего изменения для конкурентной записи.</summary>
    [Column(ColumnNames.ChangedAt)] public DateTime? ChangedAt { get; init; }
    /// <summary>Родитель внутри доступной выборки; внешний родитель не раскрывается.</summary>
    public int? VisibleParent { get; init; }
    /// <summary>Ветка содержит узлы.</summary>
    public bool HasChildren { get; init; }
    /// <summary>Узел совпал с поиском, а не показан только как предок.</summary>
    public bool Match { get; init; }
    /// <summary>Полное число совпадений до ограничения выдачи.</summary>
    public int Total { get; init; }
    /// <summary>Снимок для режимов выбора.</summary>
    public BranchChoice Choice => new(Id, Name, L, R);
    /// <summary>Сравнивает содержимое и версию двух снимков одной записи.</summary>
    public bool Same(BudgetLine? other) => other != null && Choice == other.Choice &&
        Parent == other.Parent && ChangedAt == other.ChangedAt;
}

/// <summary>Разрешения текущего SQL-подключения на чтение и изменение справочника.</summary>
public sealed record BudgetLineRights
{
    /// <summary>Чтение представления.</summary>
    public bool Browse { get; init; }
    /// <summary>Чтение базовой таблицы и аудита.</summary>
    public bool Inspect { get; init; }
    /// <summary>Создание.</summary>
    public bool Create { get; init; }
    /// <summary>Правка и перенос.</summary>
    public bool Edit { get; init; }
    /// <summary>Удаление по контракту базы.</summary>
    public bool Delete { get; init; }
}

/// <summary>Режим чтения дерева, пути или проверки выбранных записей.</summary>
public enum BudgetLineRead
{
    /// <summary>Корни или прямые дети.</summary>
    Level,
    /// <summary>Точный набор кодов.</summary>
    Selected,
    /// <summary>Выбранные записи и их предки.</summary>
    Path,
    /// <summary>Совпадения и пути к ним.</summary>
    Filter,
    /// <summary>Полная ветвь.</summary>
    Branch,
    /// <summary>Допустимые родители без собственной ветви.</summary>
    Parents,
    /// <summary>Восстановление раскрытых уровней.</summary>
    Reopen
}

/// <summary>Операция карточки или дерева.</summary>
public enum BudgetLineAction
{
    /// <summary>Изменение существующей записи.</summary>
    Edit,
    /// <summary>Создание верхней или дочерней записи.</summary>
    Create,
    /// <summary>Несохранённая копия одной карточки.</summary>
    Copy,
    /// <summary>Перестановка относительно соседа.</summary>
    Reorder,
    /// <summary>Переподчинение.</summary>
    Move,
    /// <summary>Удаление по контракту базы.</summary>
    Delete
}

/// <summary>Проверенная команда изменения одной записи или её положения.</summary>
public sealed record BudgetLineChange(BudgetLineAction Action, BudgetLine? Original, BudgetLine? Target, string Name)
{
    /// <summary>Узел, на который выполнен жест, для проверки устаревшей опоры.</summary>
    public BudgetLine? DropTarget { get; init; }
    /// <summary>Опорный сосед перестановки.</summary>
    public BudgetLine? Anchor { get; init; }
    /// <summary>Вставка после опорного соседа.</summary>
    public bool After { get; init; }
    /// <summary>Перемещение в конец группы без явного L, если опорный сосед последний.</summary>
    public bool AppendAfterEnd { get; init; }
    /// <summary>Позиция следующего соседа для вставки после drop-узла.</summary>
    public int? PositionL { get; init; }
    /// <summary>Использовать L следующего соседа вместо обмена или reparent.</summary>
    public bool UseNextPosition { get; init; }
    /// <summary>При переименовании сохранить исходного родителя, не обращаясь к нему вне области.</summary>
    public bool PreserveParent { get; init; }

    /// <summary>Проверяет структуру команды до SQL; сервер повторяет проверку под блокировками.</summary>
    public void Validate(BudgetLineRights rights, int? rootId)
    {
        if (!rights.Browse || !rights.Inspect || Action switch
        {
            BudgetLineAction.Create or BudgetLineAction.Copy => !rights.Create,
            BudgetLineAction.Delete => !rights.Delete,
            BudgetLineAction.Edit or BudgetLineAction.Move or BudgetLineAction.Reorder => !rights.Edit,
            _ => true
        }) throw new UnauthorizedAccessException("Операция со статьёй бюджета недоступна.");
        if (Action != BudgetLineAction.Create && Original is not { Id: > 0 } ||
            Target is { Id: <= 0 } || Action == BudgetLineAction.Create && Original != null)
            throw new FormatException("Не определена статья бюджета.");
        if (Action == BudgetLineAction.Delete) return;
        if (Name.Trim().Length is 0 or > 50) throw new FormatException("Введите название длиной до 50 символов.");
        if (rootId.HasValue && (Action == BudgetLineAction.Create && Target == null ||
            Action == BudgetLineAction.Delete && Original?.Id == rootId ||
            Action is BudgetLineAction.Move or BudgetLineAction.Reorder && Original?.Id == rootId ||
            Action == BudgetLineAction.Edit && Original?.Id == rootId && !PreserveParent && Original.Parent != Target?.Id))
            throw new FormatException("Операция выходит за ограничивающий корень.");
        if (Action == BudgetLineAction.Reorder && (Target == null || Original!.Parent != Target.Parent))
            throw new FormatException("Для перестановки нужен сосед с тем же родителем.");
        if (Action is BudgetLineAction.Edit or BudgetLineAction.Move or BudgetLineAction.Reorder && Target != null &&
            Target.L >= Original!.L && Target.L <= Original.R)
            throw new FormatException("Нельзя переместить статью в собственную ветвь.");
        if (Action == BudgetLineAction.Move && Original!.Parent == Target?.Id)
            throw new FormatException("Статья уже находится в этой ветви.");
    }
}
