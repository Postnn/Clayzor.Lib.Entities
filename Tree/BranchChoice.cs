namespace Clayzor.Lib.Entities.Tree;

/// <summary>Снимок выбора узла в пределах одного каталога.</summary>
public sealed record BranchChoice(int Id, string Name, long Left, long Right, int Catalog = 0)
{
    private bool Related(BranchChoice other) => Catalog == other.Catalog &&
        (Left < other.Left && Right > other.Right || other.Left < Left && other.Right > Right);

    /// <summary>Возвращает новый набор, учитывая скрытые отметки.</summary>
    public BranchChoice[] Toggle(BranchChoice[] current, bool independent = false) =>
        current.Any(x => x.Id == Id && x.Catalog == Catalog)
            ? current.Where(x => x.Id != Id || x.Catalog != Catalog).ToArray()
            : [..current.Where(x => independent || !Related(x)), this];

    /// <summary>Не исправляет конфликт предвыбора без решения пользователя.</summary>
    public static bool Conflict(BranchChoice[] rows) => rows.Any(x => rows.Any(x.Related));

    /// <summary>Разбор положительных целых кодов без префиксных совпадений.</summary>
    public static int[] Codes(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        return text.Split(',', StringSplitOptions.TrimEntries).Select(x =>
            x.All(char.IsAsciiDigit) && int.TryParse(x, out int id) && id > 0 ? id
                : throw new FormatException("Неверный код узла.")).Distinct().ToArray();
    }
}
