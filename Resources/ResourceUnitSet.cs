namespace Clayzor.Lib.Entities.Resources;

/// <summary>Единицы одного ресурса. Документ выбирает код единицы, упаковку — по коду строки.</summary>
public sealed class ResourceUnitSet(int resourceId, ResourceOption? main, int? scale, IReadOnlyList<ResourceExtraUnit> extra)
{
    /// <summary>Код ресурса для проверки зависимости выбора.</summary>
    public int ResourceId => resourceId;
    /// <summary>Основная единица после смены ресурса.</summary>
    public ResourceOption? Main => main;
    /// <summary>Строки упаковок до устранения повторных кодов единиц.</summary>
    public IReadOnlyList<ResourceExtraUnit> Extra => extra;

    /// <summary>Основная единица идёт первой. Повторный код не дублирует вариант выбора.</summary>
    public IReadOnlyList<ResourceOption> Choices()
    {
        var items = new Dictionary<int, ResourceOption>();
        if (main is { Id: > 0 }) items.Add(main.Id, main);
        foreach (var row in extra.Where(x => x.UnitId > 0))
            items.TryAdd(row.UnitId, new ResourceOption { Id = row.UnitId, Name = row.Name });
        return items.Values.ToArray();
    }

    /// <summary>Только для основной единицы и строк с массой брутто, включая значение «не указано».</summary>
    public IReadOnlyList<ResourceOption> Packages(int unitId)
    {
        if (main == null || unitId != main.Id) return [];
        var items = extra.Where(x => x.Gross.HasValue && x.UnitId > 0)
            .Select(x => new ResourceOption { Id = x.Id, Name = x.Name }).ToList();
        if (items.Count > 0) items.Add(new ResourceOption { Id = -1, Name = "<не указано>" });
        return items;
    }

    /// <summary>Резерв применяется только при отсутствии точности. Личная точность относится к основной единице.</summary>
    public int Precision(int unitId, int fallback, int? personScale = null)
    {
        if (main?.Id == unitId) return personScale ?? scale ?? fallback;
        var values = extra.Where(x => x.UnitId == unitId && unitId > 0).Select(x => x.Scale ?? fallback).Distinct().ToArray();
        return values.Length switch
        {
            0 => fallback,
            1 => values[0],
            _ => throw new InvalidOperationException("Неоднозначная точность дополнительной единицы.")
        };
    }

    private double Factor(int id)
    {
        if (main == null || id <= 0) throw new InvalidOperationException("Отсутствует единица измерения.");
        var factors = extra.Where(x => x.UnitId == id).Select(x => x.Coefficient);
        if (main.Id == id) factors = factors.Prepend(1d);
        var values = factors.Distinct().ToArray();
        if (values.Length != 1 || values[0] is not double value || value <= 0 || !double.IsFinite(value))
            throw new InvalidOperationException("Коэффициент единицы не задан или неоднозначен.");
        return value;
    }

    /// <summary>Отношение коэффициентов по Resource.ConvertionCoefficient из V3.</summary>
    public double ConversionCoefficient(int fromUnit, int toUnit)
    {
        var result = Factor(toUnit) / Factor(fromUnit);
        return result > 0 && double.IsFinite(result) ? result : throw new InvalidOperationException("Недопустимый коэффициент пересчёта.");
    }

    /// <summary>Пересчёт количества по формуле документа MRIS.</summary>
    public double ConvertQuantity(double quantity, int fromUnit, int toUnit)
    {
        var result = quantity / ConversionCoefficient(fromUnit, toUnit);
        return double.IsFinite(result) ? result : throw new OverflowException("Количество за пределами диапазона.");
    }
}
