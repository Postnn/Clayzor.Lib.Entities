using System.Xml.Linq;
using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Entities.Resources;

/// <summary>Точность ресурса и явные правки по кодам связей конкретного окна.</summary>
public sealed class ResourceScales(int resourceId)
{
    private readonly Dictionary<int, string> _edits = [];
    private string? _personal;
    private ResourceUsage? _context;

    /// <summary>Снимок последнего чтения. Пустая выдача отличается от отсутствия загрузки.</summary>
    public ResourceUsage[]? Rows { get; private set; }
    /// <summary>Единственная связь, подтверждённая адресом и списком доступных лиц.</summary>
    public ResourceUsage? Context => _context;
    /// <summary>Индивидуальный ввод на основной вкладке.</summary>
    public string Personal => _personal ?? _context?.Scale?.ToString() ?? "";
    /// <summary>Рабочие изменения в любом из представлений.</summary>
    public bool Modified => _personal != null || _edits.Count > 0;
    /// <summary>Номер редакции для отбрасывания запоздалых ответов.</summary>
    public int Revision { get; private set; }

    /// <summary>Заменяет исходный снимок после загрузки нового ресурса.</summary>
    public void Load(ResourceUsage[] rows, int[]? people)
    {
        Rows = rows;
        var matches = people is [var person] ? rows.Where(x => x.PersonId == person).ToArray() : [];
        _context = matches is [var link] && link.Id > 0 ? link : null;
        Reset();
    }

    /// <summary>Сбрасывает только неподтверждённые правки.</summary>
    public void Reset()
    {
        _personal = null;
        _edits.Clear();
        Revision++;
    }

    /// <summary>Явный ноль имеет приоритет над общей точностью.</summary>
    public int Effective(int general) => _context?.Scale ?? general;

    /// <summary>Есть ввод на вкладке, который нужно показать и после её повторного открытия.</summary>
    public bool Editing(int id) => _edits.ContainsKey(id);

    /// <summary>Текст редактируемой строки сохраняется при пагинации.</summary>
    public string Text(ResourceUsage row) => _edits.GetValueOrDefault(row.Id, row.Scale?.ToString() ?? "");

    /// <summary>Установить значение одного из двух редакторов без записи в базу.</summary>
    public void Edit(ResourceUsage row, string? value, bool personal = false)
    {
        if (Rows == null || !Rows.Contains(row) || (personal && row != _context))
            throw new FormatException("Не подтверждена связь с лицом.");
        value = value?.Trim() ?? "";
        var clean = value == (row.Scale?.ToString() ?? "");
        if (personal) _personal = clean ? null : value;
        else if (clean) _edits.Remove(row.Id);
        else _edits[row.Id] = value;
        Revision++;
    }

    /// <summary>Проверяет конфликт двух представлений до выполнения SQL.</summary>
    private int Value(ResourceUsage row)
    {
        var main = row == _context ? _personal : null;
        var other = _edits.GetValueOrDefault(row.Id);
        if (main != null && other != null && main != other)
            throw new FormatException($"Для лица «{row.Name}» указана разная точность на двух вкладках.");
        var text = main ?? other;
        if (text is not [>= '0' and <= '8']) throw new FormatException($"Укажите для «{row.Name}» точность от 0 до 8.");
        return text[0] - '0';
    }

    /// <summary>В пакет входят только изменённые строки. Для индивидуального поля проверяется уникальность связи.</summary>
    public string? Changes(int id, int? only = null)
    {
        if (id != resourceId || id <= 0) throw new FormatException("Изменился ресурс.");
        var links = new XElement("links");
        foreach (var row in Rows ?? [])
        {
            if (only.HasValue && only != row.Id) continue;
            var personal = _context == row && _personal != null;
            if (!_edits.ContainsKey(row.Id) && !personal) continue;
            links.Add(new XElement("change", new XAttribute("id", row.Id), new XAttribute("person", row.PersonId),
                new XAttribute("old", row.Scale ?? -1), new XAttribute("scale", Value(row)),
                new XAttribute("unique", personal ? 1 : 0)));
        }
        return links.HasElements ? links.ToString(SaveOptions.DisableFormatting) : null;
    }

    /// <summary>Фиксирует только подтверждённые значения и не снимает более новые правки.</summary>
    public void Accept(string? changes)
    {
        if (changes == null || Rows == null) return;
        var saved = XElement.Parse(changes).Elements("change").ToDictionary(x => (int)x.Attribute("id")!, x => (int)x.Attribute("scale")!);
        Rows = Rows.Select(row =>
        {
            if (!saved.TryGetValue(row.Id, out var value)) return row;
            var updated = row with { Scale = value };
            if (_edits.GetValueOrDefault(row.Id) == value.ToString()) _edits.Remove(row.Id);
            if (_context == row)
            {
                _context = updated;
                if (_personal == value.ToString()) _personal = null;
            }
            return updated;
        }).ToArray();
        Revision++;
    }
}
