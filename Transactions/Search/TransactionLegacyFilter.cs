using System.Globalization;
using System.Text.RegularExpressions;

namespace Clayzor.Lib.Entities.Transactions;

/// <summary>Разбор доказанных параметров makeFilter в общее дерево поиска.</summary>
public static class TransactionLegacyFilter
{
    private static readonly HashSet<string> KnownKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "text", "date", "Date", "ChangeDate", "TransactionType", "summ", "TransactionValuta",
        "TransactionChange", "TransactionStoreB", "TransactionStoreA", "TransactionPersonB", "TransactionPersonA",
        "TranBBank", "TranABank", "TranBInDoc", "TranAInDoc", "TranKindBResident", "TranKindAResident",
        "TransactionSubDoc", "TransactionDocument", "TransactionProjectB", "TransactionProjectA", "TransactionCPMode",
        "sign1", "doc1", "nosz", "l1", "l2"
    };

    /// <summary>Преобразует вход без чтения ожидаемых результатов и без SQL из клиента.</summary>
    public static TransactionFilterNode? Parse(IReadOnlyDictionary<string, string?> input)
    {
        var values = new Dictionary<string, string?>(input, StringComparer.OrdinalIgnoreCase);
        if (values.Keys.Any(key => !KnownKeys.Contains(key)))
            throw new FormatException("Неизвестный параметр фильтра операций.");
        var nodes = new List<TransactionFilterNode>();
        if (values.TryGetValue("text", out var text) && !string.IsNullOrEmpty(text))
        {
            if (text.All(c => c is >= '0' and <= '9'))
            {
                if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
                    throw new FormatException("Код операции превышает допустимый диапазон.");
                nodes.Add(Leaf(TransactionFilterField.Id, TransactionFilterOperator.Equals, id));
            }
            else nodes.Add(Leaf(TransactionFilterField.Description, TransactionFilterOperator.Contains, text));
        }
        AddDates(values, "date", TransactionFilterField.Date, false, nodes);
        AddDates(values, "ChangeDate", TransactionFilterField.ChangedAt, true, nodes);
        if (values.TryGetValue("TransactionType", out var type) && !string.IsNullOrEmpty(type))
        {
            var code = Int(type, "TransactionType");
            if (code is -1 or -2 or -3)
                nodes.Add(Leaf(TransactionFilterField.GroupId, TransactionFilterOperator.Equals, -code));
            else nodes.Add(Leaf(TransactionFilterField.TypeId, TransactionFilterOperator.Equals, code));
        }
        AddAmount(values, nodes);
        AddNullableInt(values, "TransactionValuta", TransactionFilterField.CurrencyId, nodes);
        AddNullableInt(values, "TransactionChange", TransactionFilterField.ChangedBy, nodes);
        AddNullableInt(values, "TransactionStoreB", TransactionFilterField.StoreBeforeId, nodes);
        AddNullableInt(values, "TransactionStoreA", TransactionFilterField.StoreAfterId, nodes);
        AddPerson(values, false, nodes);
        AddPerson(values, true, nodes);
        AddResident(values, false, nodes);
        AddResident(values, true, nodes);
        AddSubDocuments(values, nodes);
        AddDocument(values, nodes);
        AddProjects(values, nodes);
        if (values.ContainsKey("sign1"))
            nodes.Add(Special(TransactionSpecialKind.BasisSigned, employeeId: 7));
        if (values.ContainsKey("doc1"))
            nodes.Add(Leaf(TransactionFilterField.ProofDocumentId, TransactionFilterOperator.IsNull, null));
        if (values.ContainsKey("nosz"))
            nodes.Add(Leaf(TransactionFilterField.BasisDocumentId, TransactionFilterOperator.IsNull, null));
        if (values.ContainsKey("l1")) nodes.Add(Special(TransactionSpecialKind.PhysicalBefore));
        if (values.ContainsKey("l2")) nodes.Add(Special(TransactionSpecialKind.PhysicalAfter));
        return nodes.Count == 0 ? null : new TransactionFilterNode.Group(TransactionFilterLogic.And, nodes);
    }

    private static void AddDates(Dictionary<string, string?> values, string key, TransactionFilterField field,
        bool nullWhenEmpty, List<TransactionFilterNode> nodes)
    {
        if (!values.TryGetValue(key, out var raw)) return;
        if (string.IsNullOrEmpty(raw))
        {
            if (nullWhenEmpty) nodes.Add(Leaf(field, TransactionFilterOperator.IsNull, null));
            return;
        }
        var parts = raw.Split(';');
        if (parts.Length > 2) throw new FormatException($"Неверный период «{key}».");
        var from = ParseDate(parts[0], key);
        var to = ParseDate(parts.Length > 1 ? parts[1] : "", key);
        if (from.HasValue && to.HasValue && from > to) throw new FormatException("Начало периода позже окончания.");
        if (from.HasValue) nodes.Add(Leaf(field, TransactionFilterOperator.GreaterThanOrEqual, from.Value));
        if (to.HasValue) nodes.Add(Leaf(field, TransactionFilterOperator.LessThan, to.Value.AddDays(1)));
    }

    private static DateTime? ParseDate(string value, string key)
    {
        if (string.IsNullOrEmpty(value)) return null;
        return DateTime.TryParseExact(value, "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : throw new FormatException($"Неверная дата в параметре «{key}».");
    }

    private static void AddAmount(Dictionary<string, string?> values, List<TransactionFilterNode> nodes)
    {
        if (!values.TryGetValue("summ", out var raw)) return;
        if (raw == "")
        {
            nodes.Add(Leaf(TransactionFilterField.Amount, TransactionFilterOperator.IsNull, null));
            return;
        }
        var parts = raw.Split(';');
        if (parts.Length > 2) throw new FormatException("Неверный диапазон суммы.");
        var from = ParseDecimal(parts[0]);
        var to = ParseDecimal(parts.Length > 1 ? parts[1] : "");
        if (from.HasValue && to.HasValue && from > to) throw new FormatException("Начало суммы больше окончания.");
        if (from.HasValue && from == to)
        {
            nodes.Add(Leaf(TransactionFilterField.Amount, TransactionFilterOperator.Equals, from.Value));
            return;
        }
        if (from.HasValue) nodes.Add(Leaf(TransactionFilterField.Amount, TransactionFilterOperator.GreaterThanOrEqual, from.Value));
        if (to.HasValue) nodes.Add(Leaf(TransactionFilterField.Amount, TransactionFilterOperator.LessThanOrEqual, to.Value));
    }

    private static decimal? ParseDecimal(string value) => string.IsNullOrEmpty(value) ? null :
        decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var result)
            ? result
            : throw new FormatException("Неверная сумма фильтра.");

    private static void AddNullableInt(Dictionary<string, string?> values, string key, TransactionFilterField field,
        List<TransactionFilterNode> nodes)
    {
        if (!values.TryGetValue(key, out var raw)) return;
        nodes.Add(string.IsNullOrEmpty(raw)
            ? Leaf(field, TransactionFilterOperator.IsNull, null)
            : Leaf(field, TransactionFilterOperator.Equals, Int(raw, key)));
    }

    private static void AddPerson(Dictionary<string, string?> values, bool after, List<TransactionFilterNode> nodes)
    {
        var key = after ? "TransactionPersonA" : "TransactionPersonB";
        if (!values.TryGetValue(key, out var raw)) return;
        var bankKey = after ? "TranABank" : "TranBBank";
        var inDoc = values.ContainsKey(after ? "TranAInDoc" : "TranBInDoc");
        var bank = values.TryGetValue(bankKey, out var flag) && flag == "1";
        var side = new List<TransactionFilterNode>();
        if (!string.IsNullOrEmpty(raw))
        {
            var id = Int(raw, key);
            var direct = Leaf(after ? TransactionFilterField.PersonAfterId : TransactionFilterField.PersonBeforeId,
                TransactionFilterOperator.Equals, id);
            if (inDoc)
            {
                var manager = Leaf(after ? TransactionFilterField.ManagerAfterId : TransactionFilterField.ManagerBeforeId,
                    TransactionFilterOperator.Equals, id);
                side.Add(new TransactionFilterNode.Group(TransactionFilterLogic.Or, [direct, manager]));
            }
            else side.Add(direct);
        }
        else if (!bank)
            side.Add(Leaf(after ? TransactionFilterField.PersonAfterId : TransactionFilterField.PersonBeforeId,
                TransactionFilterOperator.IsNull, null));
        if (bank)
            side.Add(Leaf(after ? TransactionFilterField.BankAfter : TransactionFilterField.BankBefore,
                TransactionFilterOperator.Equals, true));
        if (side.Count > 0) nodes.Add(new TransactionFilterNode.Group(TransactionFilterLogic.And, side));
    }

    private static void AddResident(Dictionary<string, string?> values, bool after, List<TransactionFilterNode> nodes)
    {
        var key = after ? "TranKindAResident" : "TranKindBResident";
        if (!values.TryGetValue(key, out var raw)) return;
        nodes.Add(Leaf(after ? TransactionFilterField.ResidentAfter : TransactionFilterField.ResidentBefore,
            TransactionFilterOperator.Equals, raw == "0"));
    }

    private static void AddSubDocuments(Dictionary<string, string?> values, List<TransactionFilterNode> nodes)
    {
        if (!values.TryGetValue("TransactionSubDoc", out var raw) || string.IsNullOrEmpty(raw)) return;
        var negate = raw.EndsWith(":N", StringComparison.OrdinalIgnoreCase);
        var list = negate ? raw[..^2] : raw;
        var ids = list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => (object)Int(x, "TransactionSubDoc")).Distinct().ToArray();
        if (ids.Length == 0) return;
        nodes.Add(new TransactionFilterNode.Leaf(new(TransactionFilterField.ProofTypeId, TransactionFilterOperator.Equals, null)
        {
            Values = ids,
            Negate = negate
        }));
    }

    private static void AddDocument(Dictionary<string, string?> values, List<TransactionFilterNode> nodes)
    {
        if (!values.TryGetValue("TransactionDocument", out var raw)) return;
        if (string.IsNullOrEmpty(raw))
        {
            nodes.Add(Leaf(TransactionFilterField.BasisDocumentId, TransactionFilterOperator.IsNull, null));
            return;
        }
        var id = Int(raw, "TransactionDocument");
        nodes.Add(new TransactionFilterNode.Group(TransactionFilterLogic.Or,
        [
            Leaf(TransactionFilterField.BasisDocumentId, TransactionFilterOperator.Equals, id),
            Leaf(TransactionFilterField.ProofDocumentId, TransactionFilterOperator.Equals, id),
            Leaf(TransactionFilterField.ContractDocumentId, TransactionFilterOperator.Equals, id),
            Leaf(TransactionFilterField.AnnexDocumentId, TransactionFilterOperator.Equals, id)
        ]));
    }

    private static void AddProjects(Dictionary<string, string?> values, List<TransactionFilterNode> nodes)
    {
        var hasBefore = values.TryGetValue("TransactionProjectB", out var before);
        var hasAfter = values.TryGetValue("TransactionProjectA", out var after);
        var cross = values.TryGetValue("TransactionCPMode", out var rawMode) && Int(rawMode ?? "", "TransactionCPMode") == 1;
        if (cross && hasBefore != hasAfter)
            throw new FormatException("Укажите оба проекта или снимите оба условия.");
        if (cross && !hasBefore)
        {
            nodes.Add(Special(TransactionSpecialKind.DifferentProjects));
            return;
        }
        if (cross)
        {
            nodes.Add(new TransactionFilterNode.Special(new(TransactionSpecialKind.CrossProjects)
            {
                Project = Project(after), OtherProject = Project(before)
            }));
            return;
        }
        if (hasBefore) nodes.Add(ProjectNode(Project(before), false));
        if (hasAfter) nodes.Add(ProjectNode(Project(after), true));
    }

    private static TransactionFilterNode ProjectNode(TransactionProjectSpec project, bool after)
    {
        if (!project.Id.HasValue)
            return Leaf(after ? TransactionFilterField.ProjectAfterId : TransactionFilterField.ProjectBeforeId,
                TransactionFilterOperator.IsNull, null);
        if (project.IncludeChildren)
            return new TransactionFilterNode.Special(new(TransactionSpecialKind.Project) { After = after, Project = project });
        return Leaf(after ? TransactionFilterField.ProjectAfterId : TransactionFilterField.ProjectBeforeId,
            project.Negate ? TransactionFilterOperator.NotEquals : TransactionFilterOperator.Equals, project.Id.Value);
    }

    private static TransactionProjectSpec Project(string? raw)
    {
        if (raw is null) throw new FormatException("Укажите оба проекта или снимите оба условия.");
        if (raw == "") return new(null);
        var match = Regex.Match(raw, @"^(?<id>\d+)(?<flags>N|C|NC|CN)?$", RegexOptions.CultureInvariant);
        if (!match.Success) throw new FormatException("Неверный модификатор бизнес-проекта.");
        var flags = match.Groups["flags"].Value;
        return new(int.Parse(match.Groups["id"].Value, CultureInfo.InvariantCulture),
            flags.Contains('C'), flags.Contains('N'));
    }

    private static int Int(string? value, string key) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result)
            ? result
            : throw new FormatException($"Параметр «{key}» должен содержать целый код.");

    private static TransactionFilterNode Leaf(TransactionFilterField field, TransactionFilterOperator op, object? value) =>
        new TransactionFilterNode.Leaf(new(field, op, value));

    private static TransactionFilterNode Special(TransactionSpecialKind kind, int employeeId = 0) =>
        new TransactionFilterNode.Special(new(kind) { EmployeeId = employeeId });
}
