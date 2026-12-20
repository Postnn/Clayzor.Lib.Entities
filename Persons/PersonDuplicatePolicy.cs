using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Clayzor.Lib.Entities.Inventory;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Безопасная группа совпадений одного найденного лица.</summary>
public sealed record PersonDuplicateGroup(int PersonId, string Nickname, bool CanOpen,
    IReadOnlyList<PersonSaveIssue> Issues);

/// <summary>Явный исход диалога совпадений.</summary>
public enum PersonDuplicateOutcome
{
    /// <summary>Выбрано существующее лицо.</summary>
    Existing,
    /// <summary>Подтверждён текущий снимок нового/редактируемого объекта.</summary>
    Confirmed
}

/// <summary>Результат без кодирования действия в подписи.</summary>
public sealed record PersonDuplicateDecision(PersonDuplicateOutcome Outcome, int PersonId);

/// <summary>Права, безопасная группировка и привязка согласия к снимку данных.</summary>
public static class PersonDuplicatePolicy
{
    /// <summary>Полное совпадение требует роли 11/12; частичные используют общее право записи.</summary>
    public static bool CanContinue(IEnumerable<PersonSaveIssue> issues, bool writeGranted,
        Employee employee, int targetPersonId)
    {
        if (!writeGranted) return false;
        return issues.Any(issue => issue.R == 0)
            ? PersonAccessPolicy.CanConfirmDuplicate(employee, targetPersonId)
            : true;
    }

    /// <summary>Группирует по PersonID и скрывает поля/подпись при Granted=false.</summary>
    public static PersonDuplicateGroup[] Group(IEnumerable<PersonSaveIssue> issues) => issues
        .GroupBy(issue => issue.PersonId)
        .OrderBy(group => group.Key)
        .Select(group =>
        {
            var granted = group.All(issue => issue.Granted);
            return new PersonDuplicateGroup(group.Key, granted ? group.First().Nickname : "Недоступно", granted,
                group.Select(issue => granted ? issue : new PersonSaveIssue
                {
                    R = issue.R, PersonId = issue.PersonId, Nickname = "Недоступно", Field = "", Value = null, Granted = false
                }).ToArray());
        }).ToArray();

    /// <summary>Вычисляет необратимый хэш стабильного порядка входных полей.</summary>
    public static string Snapshot(IEnumerable<string?> fields)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(fields.ToArray())));
        return Convert.ToHexString(bytes);
    }

    /// <summary>Согласие действует только для неизменённого снимка.</summary>
    public static bool SameSnapshot(string expected, string actual) =>
        expected.Length == 64 && string.Equals(expected, actual, StringComparison.Ordinal);

    /// <summary>Подтверждение допустимо для ID=0 нового объекта, но только при той же версии и праве.</summary>
    public static PersonDuplicateDecision? Confirm(int targetPersonId, string expected, string actual, bool canContinue) =>
        targetPersonId >= 0 && canContinue && SameSnapshot(expected, actual)
            ? new(PersonDuplicateOutcome.Confirmed, targetPersonId) : null;

    /// <summary>Выбор существующего лица возвращает только положительный ID и не подтверждает запись текущего.</summary>
    public static PersonDuplicateDecision? SelectExisting(int personId, string expected, string actual) =>
        personId > 0 && SameSnapshot(expected, actual)
            ? new(PersonDuplicateOutcome.Existing, personId) : null;
}
