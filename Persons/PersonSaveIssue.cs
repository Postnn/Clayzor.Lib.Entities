using System.ComponentModel.DataAnnotations.Schema;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Совпадение, возвращаемое процедурой сохранения карточки лица.</summary>
public sealed class PersonSaveIssue
{
    internal string? CommandSnapshot { get; set; }
    internal string? ContextSnapshot { get; set; }
    internal SaveAction Action { get; set; }

    /// <summary>Признак полного совпадения: 0 — полное, иное — частичное.</summary>
    public int R { get; set; }

    /// <summary>Код найденного лица.</summary>
    [Column(PersonSaveIssueColumns.КодЛица)]
    public int PersonId { get; set; }

    /// <summary>Псевдоним найденного лица.</summary>
    [Column(PersonSaveIssueColumns.Кличка)]
    public string Nickname { get; set; } = string.Empty;

    /// <summary>Совпавшее поле.</summary>
    [Column(PersonSaveIssueColumns.Поле)]
    public string Field { get; set; } = string.Empty;

    /// <summary>Совпавшее значение; NULL сохраняется как отсутствие значения.</summary>
    [Column(PersonSaveIssueColumns.Значение)]
    public string? Value { get; set; }

    /// <summary>Разрешён ли показ сведений о совпадении.</summary>
    [Column(PersonSaveIssueColumns.Доступ)]
    public bool Granted { get; set; }
}

/// <summary>Результат сохранения: новый код и набор совпадений читаются вместе.</summary>
public sealed record PersonSaveResult(int NewId, IReadOnlyList<PersonSaveIssue> Issues);
