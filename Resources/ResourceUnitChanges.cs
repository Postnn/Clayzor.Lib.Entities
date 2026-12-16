using System.Globalization;
using System.Xml.Linq;

namespace Clayzor.Lib.Entities.Resources;

/// <summary>Исходные и рабочие строки дополнительных единиц одной карточки.</summary>
public sealed record ResourceUnitChanges(ResourceExtraUnit[] Original, ResourceExtraUnit[] Current)
{
    /// <summary>Разбор без разделителей тысяч и без округления к масштабу SQL.</summary>
    public static decimal ParseNumber(string text, int decimals, string field)
    {
        if (!decimal.TryParse(text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var value) || value is <= 0 or > 1000000000 ||
            decimal.Round(value, decimals) != value)
            throw new FormatException($"{field} — укажите положительное число до 1 000 000 000, не более {decimals} знаков после запятой.");
        return value;
    }

    /// <summary>Неизменённые строки не перезаписываются, в том числе старые неполные строки.</summary>
    public bool Modified => !Current.SequenceEqual(Original);

    /// <summary>Снимок для проверки версии и вычисления состава изменений в общей транзакции.</summary>
    public string? ToXml(int? oldUnit, int? unit)
    {
        if (unit != oldUnit && Current.Any(x => x.Id > 0))
            throw new FormatException("Сначала удалите дополнительные единицы прежней основной единицы.");
        if (!Modified) return null;
        if (Current.Length > 0 && unit is not > 0)
            throw new FormatException("Укажите основную единицу измерения.");
        var saved = Original.ToDictionary(x => x.Id);
        var keys = new HashSet<int>();
        foreach (var row in Current)
        {
            if (row.Id == 0 || !keys.Add(row.Id) || row.Id > 0 && !saved.ContainsKey(row.Id))
                throw new FormatException("Дополнительная единица не принадлежит карточке.");
            if (saved.GetValueOrDefault(row.Id) == row) continue;
            if (row.UnitId <= 0 || row.UnitId == unit || row.Scale is null or < 0 or > 8)
                throw new FormatException("Проверьте дополнительную единицу и её точность (0–8).");
            ParseNumber(row.Amount.ToString(CultureInfo.InvariantCulture), 4, "Количество");
            ParseNumber(row.Equivalent.ToString(CultureInfo.InvariantCulture), 4, "Эквивалент");
            if (row.Gross is decimal gross) ParseNumber(gross.ToString(CultureInfo.InvariantCulture), 3, "Масса брутто");
        }

        static XElement Pack(string tag, ResourceExtraUnit row) => new(tag,
            new XAttribute("id", row.Id), new XAttribute("unit", row.UnitId),
            new XAttribute("scale", row.Scale ?? -1), new XAttribute("amount", row.Amount),
            new XAttribute("equivalent", row.Equivalent), new XAttribute("gross", row.Gross ?? -1));
        return new XElement("units", Original.Select(x => Pack("old", x)), Current.Select(x => Pack("row", x)))
            .ToString(SaveOptions.DisableFormatting);
    }
}
