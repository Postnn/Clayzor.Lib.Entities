using System.Globalization;
using System.Text;
using Clayzor.Lib.DALC;
using Dapper;

namespace Clayzor.Lib.Entities.Transactions;

/// <summary>Единый обработчик дерева условий поиска для фикстуры и SQL Server.</summary>
public static class TransactionFilter
{
    private static readonly IReadOnlyDictionary<TransactionFilterField, string> SqlFields =
        new Dictionary<TransactionFilterField, string>
        {
            [TransactionFilterField.Id] = "Id",
            [TransactionFilterField.Date] = "Date",
            [TransactionFilterField.ChangedAt] = "ChangedAt",
            [TransactionFilterField.Amount] = "Amount",
            [TransactionFilterField.AmountRub] = "AmountRub",
            [TransactionFilterField.CurrencyId] = "CurrencyId",
            [TransactionFilterField.TypeId] = "TypeId",
            [TransactionFilterField.GroupId] = "GroupId",
            [TransactionFilterField.ChangedBy] = "ChangedBy",
            [TransactionFilterField.StoreBeforeId] = "StoreBeforeId",
            [TransactionFilterField.StoreAfterId] = "StoreAfterId",
            [TransactionFilterField.PersonBeforeId] = "PersonBeforeId",
            [TransactionFilterField.PersonAfterId] = "PersonAfterId",
            [TransactionFilterField.ManagerBeforeId] = "ManagerBeforeId",
            [TransactionFilterField.ManagerAfterId] = "ManagerAfterId",
            [TransactionFilterField.ProjectBeforeId] = "ProjectBeforeId",
            [TransactionFilterField.ProjectAfterId] = "ProjectAfterId",
            [TransactionFilterField.BasisDocumentId] = "BasisDocumentId",
            [TransactionFilterField.ProofDocumentId] = "ProofDocumentId",
            [TransactionFilterField.ContractDocumentId] = "ContractDocumentId",
            [TransactionFilterField.AnnexDocumentId] = "AnnexDocumentId",
            [TransactionFilterField.ProofTypeId] = "ProofTypeId",
            [TransactionFilterField.Description] = "Description",
            [TransactionFilterField.BankBefore] = "BankBefore",
            [TransactionFilterField.BankAfter] = "BankAfter",
            [TransactionFilterField.ResidentBefore] = "ResidentBefore",
            [TransactionFilterField.ResidentAfter] = "ResidentAfter",
            [TransactionFilterField.PersonBeforeName] = "PersonBeforeName",
            [TransactionFilterField.PersonAfterName] = "PersonAfterName",
            [TransactionFilterField.ProjectBeforeName] = "ProjectBeforeName",
            [TransactionFilterField.ProjectAfterName] = "ProjectAfterName",
            [TransactionFilterField.StoreBeforeName] = "StoreBeforeName",
            [TransactionFilterField.StoreAfterName] = "StoreAfterName",
            [TransactionFilterField.ProofDocumentNumber] = "ProofDocumentNumber"
        };

    /// <summary>Применяет проверенное дерево к синтетической или загруженной проекции.</summary>
    public static TransactionFilterResult Apply(IEnumerable<TransactionSearchRow> rows,
        TransactionFilterNode? root, TransactionFilterContext? context = null)
    {
        Validate(root);
        var facts = context ?? new TransactionFilterContext();
        var selected = rows.Where(row => root is null || Matches(root, row, facts))
            .OrderByDescending(row => row.Id).ToArray();
        return new() { Rows = selected };
    }

    /// <summary>Формирует WHERE из серверных полей и Dapper-параметров.</summary>
    public static string? BuildSql(TransactionFilterNode? root, DynamicParameters parameters)
    {
        Validate(root);
        var sql = root is null || root is TransactionFilterNode.Group { Nodes.Count: 0 } ? null : BuildNode(root, parameters);
        if (parameters.ParameterNames.Count() > 2000)
            throw new FormatException("Слишком много параметров поиска.");
        return sql;
    }

    private static bool Matches(TransactionFilterNode node, TransactionSearchRow row, TransactionFilterContext context) => node switch
    {
        TransactionFilterNode.Group group => group.Logic == TransactionFilterLogic.And
            ? group.Nodes.All(child => Matches(child, row, context))
            : group.Nodes.Any(child => Matches(child, row, context)),
        TransactionFilterNode.Leaf leaf => MatchLeaf(leaf.Condition, row),
        TransactionFilterNode.Special special => MatchSpecial(special.Condition, row, context),
        _ => throw new FormatException("Неизвестный узел фильтра.")
    };

    private static bool MatchLeaf(TransactionFilterLeaf leaf, TransactionSearchRow row)
    {
        var actual = ReadField(leaf.Field, row);
        if (leaf.Values.Count > 0)
        {
            var contains = actual is not null && leaf.Values.Any(value => Compare(actual, value) == 0);
            if (leaf.Field == TransactionFilterField.ProofTypeId && leaf.Negate)
                return row.ProofDocumentId.HasValue && row.ProofTypeId.HasValue && !contains;
            return leaf.Negate ? actual is not null && !contains : contains;
        }
        return leaf.Operator switch
        {
            TransactionFilterOperator.IsNull => actual is null,
            TransactionFilterOperator.IsNotNull => actual is not null,
            TransactionFilterOperator.Equals => actual is not null && Compare(actual, leaf.Value) == 0,
            TransactionFilterOperator.NotEquals => actual is not null && Compare(actual, leaf.Value) != 0,
            TransactionFilterOperator.GreaterThanOrEqual => actual is not null && Compare(actual, leaf.Value) >= 0,
            TransactionFilterOperator.LessThanOrEqual => actual is not null && Compare(actual, leaf.Value) <= 0,
            TransactionFilterOperator.LessThan => actual is not null && Compare(actual, leaf.Value) < 0,
            TransactionFilterOperator.GreaterThan => actual is not null && Compare(actual, leaf.Value) > 0,
            TransactionFilterOperator.Contains => actual is string text &&
                text.Contains(Convert.ToString(leaf.Value, CultureInfo.InvariantCulture) ?? "", StringComparison.OrdinalIgnoreCase),
            TransactionFilterOperator.NotContains => actual is string notText &&
                !notText.Contains(Convert.ToString(leaf.Value, CultureInfo.InvariantCulture) ?? "", StringComparison.OrdinalIgnoreCase),
            TransactionFilterOperator.StartsWith => actual is string startText &&
                startText.StartsWith(Convert.ToString(leaf.Value, CultureInfo.InvariantCulture) ?? "", StringComparison.OrdinalIgnoreCase),
            TransactionFilterOperator.NotStartsWith => actual is string notStart &&
                !notStart.StartsWith(Convert.ToString(leaf.Value, CultureInfo.InvariantCulture) ?? "", StringComparison.OrdinalIgnoreCase),
            TransactionFilterOperator.EndsWith => actual is string endText &&
                endText.EndsWith(Convert.ToString(leaf.Value, CultureInfo.InvariantCulture) ?? "", StringComparison.OrdinalIgnoreCase),
            TransactionFilterOperator.NotEndsWith => actual is string notEnd &&
                !notEnd.EndsWith(Convert.ToString(leaf.Value, CultureInfo.InvariantCulture) ?? "", StringComparison.OrdinalIgnoreCase),
            TransactionFilterOperator.IsEmpty => actual is null || actual as string == "",
            TransactionFilterOperator.IsNotEmpty => actual is not null && actual as string != "",
            _ => throw new FormatException("Недопустимый оператор фильтра.")
        };
    }

    private static bool MatchSpecial(TransactionSpecialNode special, TransactionSearchRow row, TransactionFilterContext context)
    {
        switch (special.Kind)
        {
            case TransactionSpecialKind.BasisSigned:
                return row.BasisDocumentId is int document && context.SignedByOrFor.Any(x =>
                    x.DocumentId == document && (x.EmployeeId == special.EmployeeId || x.ForEmployeeId == special.EmployeeId));
            case TransactionSpecialKind.PhysicalBefore:
                return HasPhysicalCard(row.PersonBeforeId, context);
            case TransactionSpecialKind.PhysicalAfter:
                return HasPhysicalCard(row.PersonAfterId, context);
            case TransactionSpecialKind.Project:
                return MatchProject(ReadField(special.After ? TransactionFilterField.ProjectAfterId :
                    TransactionFilterField.ProjectBeforeId, row), special.Project, context);
            case TransactionSpecialKind.DifferentProjects:
                return row.ProjectBeforeId.HasValue && row.ProjectAfterId.HasValue &&
                    row.ProjectBeforeId != row.ProjectAfterId;
            case TransactionSpecialKind.CrossProjects:
                if (special.Project is null || special.OtherProject is null)
                    throw new FormatException("Укажите оба проекта или снимите оба условия.");
                return MatchProject(row.ProjectBeforeId, special.Project.Invert(), context) &&
                    MatchProject(row.ProjectAfterId, special.OtherProject.Invert(), context);
            default:
                throw new FormatException("Неизвестное условие операции.");
        }
    }

    private static bool HasPhysicalCard(int? personId, TransactionFilterContext context) =>
        personId.HasValue && context.PhysicalOpf.TryGetValue(personId.Value, out var forms) && forms.Any(x => x is null or 0);

    private static bool MatchProject(object? actual, TransactionProjectSpec? project, TransactionFilterContext context)
    {
        if (project is null)
            throw new FormatException("Не задан бизнес-проект.");
        if (!project.Id.HasValue)
            return project.Negate ? actual is not null : actual is null;
        if (actual is null)
            return false;
        if (project.IncludeChildren && !context.Subtrees.ContainsKey(project.Id.Value))
            throw new FormatException("Поддерево бизнес-проекта недоступно. Поиск не выполнен.");
        var matches = project.IncludeChildren
            ? context.Subtrees[project.Id.Value].Contains(Convert.ToInt32(actual, CultureInfo.InvariantCulture))
            : Compare(actual, project.Id.Value) == 0;
        return project.Negate ? !matches : matches;
    }

    /// <summary>Читает типизированное значение поля для группировки и экспорта.</summary>
    public static object? ReadField(TransactionFilterField field, TransactionSearchRow row) => field switch
    {
        TransactionFilterField.Id => row.Id,
        TransactionFilterField.Date => row.Date,
        TransactionFilterField.ChangedAt => row.ChangedAt,
        TransactionFilterField.Amount => row.Amount,
        TransactionFilterField.AmountRub => row.AmountRub,
        TransactionFilterField.CurrencyId => row.CurrencyId,
        TransactionFilterField.TypeId => row.TypeId,
        TransactionFilterField.GroupId => row.GroupId,
        TransactionFilterField.ChangedBy => row.ChangedBy,
        TransactionFilterField.StoreBeforeId => row.StoreBeforeId,
        TransactionFilterField.StoreAfterId => row.StoreAfterId,
        TransactionFilterField.PersonBeforeId => row.PersonBeforeId,
        TransactionFilterField.PersonAfterId => row.PersonAfterId,
        TransactionFilterField.ManagerBeforeId => row.ManagerBeforeId,
        TransactionFilterField.ManagerAfterId => row.ManagerAfterId,
        TransactionFilterField.ProjectBeforeId => row.ProjectBeforeId,
        TransactionFilterField.ProjectAfterId => row.ProjectAfterId,
        TransactionFilterField.BasisDocumentId => row.BasisDocumentId,
        TransactionFilterField.ProofDocumentId => row.ProofDocumentId,
        TransactionFilterField.ContractDocumentId => row.ContractDocumentId,
        TransactionFilterField.AnnexDocumentId => row.AnnexDocumentId,
        TransactionFilterField.ProofTypeId => row.ProofTypeId,
        TransactionFilterField.Description => row.Description,
        TransactionFilterField.BankBefore => row.BankBefore,
        TransactionFilterField.BankAfter => row.BankAfter,
        TransactionFilterField.ResidentBefore => row.ResidentBefore,
        TransactionFilterField.ResidentAfter => row.ResidentAfter,
        TransactionFilterField.PersonBeforeName => row.PersonBeforeName,
        TransactionFilterField.PersonAfterName => row.PersonAfterName,
        TransactionFilterField.ProjectBeforeName => row.ProjectBeforeName,
        TransactionFilterField.ProjectAfterName => row.ProjectAfterName,
        TransactionFilterField.StoreBeforeName => row.StoreBeforeName,
        TransactionFilterField.StoreAfterName => row.StoreAfterName,
        TransactionFilterField.ProofDocumentNumber => row.ProofDocumentNumber,
        _ => throw new FormatException("Неизвестное поле фильтра.")
    };

    private static int Compare(object actual, object? expected)
    {
        if (expected is null)
            throw new FormatException("Не задано значение фильтра.");
        return actual switch
        {
            DateTime value => value.CompareTo(Convert.ToDateTime(expected, CultureInfo.InvariantCulture)),
            bool value => value.CompareTo(Convert.ToBoolean(expected, CultureInfo.InvariantCulture)),
            int value => value.CompareTo(Convert.ToInt32(expected, CultureInfo.InvariantCulture)),
            decimal value => value.CompareTo(Convert.ToDecimal(expected, CultureInfo.InvariantCulture)),
            string value => string.Compare(value, Convert.ToString(expected, CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase),
            _ => string.Compare(Convert.ToString(actual, CultureInfo.InvariantCulture),
                Convert.ToString(expected, CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)
        };
    }

    private static string BuildNode(TransactionFilterNode node, DynamicParameters parameters) => node switch
    {
        TransactionFilterNode.Group group => BuildGroup(group, parameters),
        TransactionFilterNode.Leaf leaf => BuildLeaf(leaf.Condition, parameters),
        TransactionFilterNode.Special special => BuildSpecial(special.Condition, parameters),
        _ => throw new FormatException("Неизвестный узел фильтра.")
    };

    private static string BuildGroup(TransactionFilterNode.Group group, DynamicParameters parameters)
    {
        var parts = group.Nodes.Select(node => BuildNode(node, parameters)).ToArray();
        if (parts.Length == 0) return "";
        if (parts.Length == 1) return parts[0];
        return $"({string.Join(group.Logic == TransactionFilterLogic.And ? " AND " : " OR ", parts)})";
    }

    private static string BuildLeaf(TransactionFilterLeaf leaf, DynamicParameters parameters)
    {
        var field = FieldSql(leaf.Field);
        if (leaf.Values.Count > 0)
        {
            var names = leaf.Values.Select(value => AddParameter(parameters, value)).ToArray();
            var list = string.Join(",", names);
            if (leaf.Field == TransactionFilterField.ProofTypeId && leaf.Negate)
                return $"({field} IS NOT NULL AND {field} NOT IN ({list}))";
            return leaf.Negate ? $"({field} IS NOT NULL AND {field} NOT IN ({list}))" : $"{field} IN ({list})";
        }
        if (leaf.Operator == TransactionFilterOperator.IsNull) return $"{field} IS NULL";
        if (leaf.Operator == TransactionFilterOperator.IsNotNull) return $"{field} IS NOT NULL";
        if (leaf.Operator == TransactionFilterOperator.IsEmpty) return $"({field} IS NULL OR {field}='')";
        if (leaf.Operator == TransactionFilterOperator.IsNotEmpty) return $"({field} IS NOT NULL AND {field}<>'')";
        var text = EscapeLike(Convert.ToString(leaf.Value, CultureInfo.InvariantCulture) ?? "");
        var parameter = AddParameter(parameters, leaf.Operator switch
        {
            TransactionFilterOperator.Contains or TransactionFilterOperator.NotContains => $"%{text}%",
            TransactionFilterOperator.StartsWith or TransactionFilterOperator.NotStartsWith => $"{text}%",
            TransactionFilterOperator.EndsWith or TransactionFilterOperator.NotEndsWith => $"%{text}",
            _ => leaf.Value
        });
        if (leaf.Operator is TransactionFilterOperator.Contains or TransactionFilterOperator.NotContains or
            TransactionFilterOperator.StartsWith or TransactionFilterOperator.NotStartsWith or
            TransactionFilterOperator.EndsWith or TransactionFilterOperator.NotEndsWith)
            return $"{field} {(leaf.Operator is TransactionFilterOperator.NotContains or TransactionFilterOperator.NotStartsWith or TransactionFilterOperator.NotEndsWith ? "NOT " : "")}LIKE {parameter} ESCAPE N'\\'";
        var operation = leaf.Operator switch
        {
            TransactionFilterOperator.Equals => "=",
            TransactionFilterOperator.NotEquals => "<>",
            TransactionFilterOperator.GreaterThanOrEqual => ">=",
            TransactionFilterOperator.LessThanOrEqual => "<=",
            TransactionFilterOperator.LessThan => "<",
            TransactionFilterOperator.GreaterThan => ">",
            _ => throw new FormatException("Недопустимый оператор фильтра.")
        };
        return $"{field} {operation} {parameter}";
    }

    private static string BuildSpecial(TransactionSpecialNode special, DynamicParameters parameters)
    {
        switch (special.Kind)
        {
            case TransactionSpecialKind.BasisSigned:
            {
                var employee = AddParameter(parameters, special.EmployeeId);
                return $"EXISTS (SELECT 1 FROM dbo.ПодписиДокументов pd WHERE pd.КодДокумента={FieldSql(TransactionFilterField.BasisDocumentId)} AND (pd.КодСотрудника={employee} OR pd.КодСотрудникаЗА={employee}))";
            }
            case TransactionSpecialKind.PhysicalBefore:
            case TransactionSpecialKind.PhysicalAfter:
                return $"EXISTS (SELECT 1 FROM Справочники.dbo.vwКарточкиФизЛиц pc WHERE pc.КодЛица={FieldSql(special.Kind == TransactionSpecialKind.PhysicalBefore ? TransactionFilterField.PersonBeforeId : TransactionFilterField.PersonAfterId)} AND ISNULL(pc.КодОргПравФормы,0)=0)";
            case TransactionSpecialKind.Project:
                return BuildProject(special.Project, special.After, parameters);
            case TransactionSpecialKind.DifferentProjects:
                return $"({FieldSql(TransactionFilterField.ProjectBeforeId)} IS NOT NULL AND {FieldSql(TransactionFilterField.ProjectAfterId)} IS NOT NULL AND {FieldSql(TransactionFilterField.ProjectBeforeId)}<>{FieldSql(TransactionFilterField.ProjectAfterId)})";
            case TransactionSpecialKind.CrossProjects:
                if (special.Project is null || special.OtherProject is null)
                    throw new FormatException("Укажите оба проекта или снимите оба условия.");
                return $"({BuildProject(special.Project.Invert(), false, parameters)} AND {BuildProject(special.OtherProject.Invert(), true, parameters)})";
            default:
                throw new FormatException("Неизвестное условие операции.");
        }
    }

    private static string BuildProject(TransactionProjectSpec? project, bool after, DynamicParameters parameters)
    {
        if (project is null) throw new FormatException("Не задан бизнес-проект.");
        var field = FieldSql(after ? TransactionFilterField.ProjectAfterId : TransactionFilterField.ProjectBeforeId);
        if (!project.Id.HasValue) return $"{field} IS {(project.Negate ? "NOT " : "")}NULL";
        var parameter = AddParameter(parameters, project.Id.Value);
        if (!project.IncludeChildren)
            return project.Negate ? $"({field} IS NOT NULL AND {field}<>{parameter})" : $"{field}={parameter}";
        var exists = $"EXISTS (SELECT 1 FROM Справочники.dbo.vwБизнесПроекты root INNER JOIN Справочники.dbo.vwБизнесПроекты child ON child.L BETWEEN root.L AND root.R WHERE root.КодБизнесПроекта={parameter} AND child.КодБизнесПроекта={field})";
        return project.Negate ? $"({field} IS NOT NULL AND NOT {exists})" : exists;
    }

    private static string EscapeLike(string value) => value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_").Replace("[", "\\[");

    internal static string FieldSql(TransactionFilterField field) =>
        $"_src.{SqlFields.GetValueOrDefault(field) ?? throw new FormatException("Неизвестное поле фильтра.")}";

    private static string AddParameter(DynamicParameters parameters, object? value)
    {
        if (value is null) throw new FormatException("Не задано значение фильтра.");
        var name = $"tx{parameters.ParameterNames.Count()}";
        parameters.Add(name, value);
        return "@" + name;
    }

    private static void Validate(TransactionFilterNode? root)
    {
        if (root is null) return;
        var count = 0;
        ValidateNode(root, 0, ref count);
    }

    private static void ValidateNode(TransactionFilterNode node, int depth, ref int count)
    {
        if (++count > 256 || depth > 16)
            throw new FormatException("Слишком сложный фильтр.");
        switch (node)
        {
            case TransactionFilterNode.Group group:
                if (group.Nodes.Count == 0 && depth > 0) throw new FormatException("Пустая группа фильтра.");
                if (!Enum.IsDefined(group.Logic)) throw new FormatException("Недопустимая связка фильтра.");
                foreach (var child in group.Nodes) ValidateNode(child, depth + 1, ref count);
                break;
            case TransactionFilterNode.Leaf leaf:
                if (!SqlFields.ContainsKey(leaf.Condition.Field) || !Enum.IsDefined(leaf.Condition.Operator))
                    throw new FormatException("Недопустимое поле или оператор фильтра.");
                if (leaf.Condition.Values.Count > 1000)
                    throw new FormatException("Слишком много значений фильтра.");
                if (leaf.Condition.Values.Count == 0 && leaf.Condition.Value is null &&
                    leaf.Condition.Operator is not TransactionFilterOperator.IsNull and not TransactionFilterOperator.IsNotNull and
                        not TransactionFilterOperator.IsEmpty and not TransactionFilterOperator.IsNotEmpty)
                    throw new FormatException("Не задано значение фильтра.");
                break;
            case TransactionFilterNode.Special special:
                if (!Enum.IsDefined(special.Condition.Kind)) throw new FormatException("Недопустимое специальное условие.");
                if (special.Condition.Kind == TransactionSpecialKind.CrossProjects &&
                    (special.Condition.Project is null || special.Condition.OtherProject is null))
                    throw new FormatException("Укажите оба проекта или снимите оба условия.");
                break;
            default:
                throw new FormatException("Неизвестный узел фильтра.");
        }
    }
}
