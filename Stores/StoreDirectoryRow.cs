using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;

namespace Clayzor.Lib.Entities.Stores;

/// <summary>Строка доступного сотруднику каталога складов.</summary>
public sealed class StoreDirectoryRow
{
    /// <summary>Код склада.</summary>
    public int Id { get; init; }
    /// <summary>Название склада или номер счёта.</summary>
    public string? Name { get; init; }
    /// <summary>Международный номер счёта.</summary>
    public string? Iban { get; init; }
    /// <summary>Филиал.</summary>
    public string? Branch { get; init; }
    /// <summary>Примечание.</summary>
    public string? Note { get; init; }
    /// <summary>Первый день действия.</summary>
    public DateTime? ValidFrom { get; init; }
    /// <summary>Последний день действия включительно.</summary>
    public DateTime? ValidThrough { get; init; }
    /// <summary>Количество строк до разбиения на страницы.</summary>
    public int Total { get; init; }

    /// <summary>Читает страницу по фрагменту текста или точному коду через представление с ограничением доступа.</summary>
    public static async Task<StoreDirectoryRow[]> ReadAsync(DbManager persons, Employee actor, string text,
        int page, int size, int[] excluded, int? kind, int[] types, CancellationToken token)
    {
        if (actor.Id <= 0) throw new UnauthorizedAccessException("Не определён сотрудник.");
        if (page < 1 || size is < 1 or > 999) throw new ArgumentOutOfRangeException(nameof(page));
        text = text.Trim();
        if (text.Length > 255) throw new FormatException("Введите не более 255 символов.");
        int? code = text.Length is > 0 and <= 9 && text.All(char.IsAsciiDigit) ? int.Parse(text) : null;
        var literal = text.Replace("~","~~").Replace("%","~%").Replace("_","~_").Replace("[","~[");
        return (await persons.QueryRequiredAsync<StoreDirectoryRow>(SQLQueries.SELECT_StoreDirectoryPage,
            new { Excluded = excluded, Kind = kind, Types = types, FilterTypes = types.Length > 0, Code = code, Pattern = text.Length == 0 ? null : $"%{literal}%",
                Start = (long)(page - 1) * size + 1, Finish = (long)page * size }, token)).ToArray();
    }
}
