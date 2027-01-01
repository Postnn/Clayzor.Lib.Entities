using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.BProjects;
using Clayzor.Lib.Entities.Inventory;

namespace Clayzor.Lib.Entities.Transactions;

/// <summary>Проверяет права и доступность корней проектных условий до чтения операций.</summary>
public static class TransactionProjectGuard
{
    /// <summary>Отклоняет проектные условия без финансовой роли и недоступные корни поддеревьев.</summary>
    public static async Task ValidateAsync(DbManager documents, DbManager people, DbManager users,
        Employee currentUser, TransactionFilterNode? root, CancellationToken cancellationToken = default)
    {
        var projectFields = false;
        var ids = new List<int>();
        Visit(root ?? new TransactionFilterNode.Group(TransactionFilterLogic.And, []));
        if (!projectFields) return;
        var access = await TransactionAccess.ReadAsync(documents, currentUser, cancellationToken);
        if (!access.CanUseProjects)
            throw new UnauthorizedAccessException("Условия по бизнес-проектам недоступны текущему сотруднику.");
        if (ids.Count == 0) return;
        var directory = new ProjectDirectory(people, users);
        foreach (var chunk in ids.Distinct().Chunk(1000))
            await directory.Read(currentUser.Id, ProjectArea.Full, ProjectRead.Selected, cancellationToken,
                ids: chunk);

        void Visit(TransactionFilterNode node)
        {
            switch (node)
            {
                case TransactionFilterNode.Group group:
                    foreach (var child in group.Nodes) Visit(child);
                    break;
                case TransactionFilterNode.Leaf leaf when leaf.Condition.Field is
                    TransactionFilterField.ProjectBeforeId or TransactionFilterField.ProjectAfterId:
                    projectFields = true;
                    AddLeaf(leaf.Condition);
                    break;
                case TransactionFilterNode.Leaf leaf when leaf.Condition.Field is
                    TransactionFilterField.ProjectBeforeName or TransactionFilterField.ProjectAfterName:
                    projectFields = true;
                    throw new FormatException("Фильтр по подписи проекта не поддерживается; выберите проект по коду.");
                case TransactionFilterNode.Special special:
                    Add(special.Condition.Project);
                    Add(special.Condition.OtherProject);
                    if (special.Condition.Kind is TransactionSpecialKind.Project or
                        TransactionSpecialKind.DifferentProjects or TransactionSpecialKind.CrossProjects)
                        projectFields = true;
                    break;
            }
        }

        void AddLeaf(TransactionFilterLeaf condition)
        {
            if (condition.Operator is TransactionFilterOperator.IsNull or TransactionFilterOperator.IsNotNull)
            {
                if (condition.Value is not null || condition.Values.Count > 0)
                    throw new FormatException("Некорректное условие пустого бизнес-проекта.");
                return;
            }
            if (condition.Operator is not (TransactionFilterOperator.Equals or TransactionFilterOperator.NotEquals))
                throw new FormatException("Бизнес-проект поддерживает только равенство, неравенство и проверку пустоты.");
            if (condition.Values.Count > 0)
            {
                foreach (var value in condition.Values) AddId(value);
                return;
            }
            AddId(condition.Value);
        }

        void AddId(object? value)
        {
            if (value is not int id || id <= 0)
                throw new FormatException("Бизнес-проект должен быть задан положительным целым кодом.");
            ids.Add(id);
        }

        void Add(TransactionProjectSpec? project)
        {
            if (project?.Id is int id) ids.Add(id);
        }
    }
}
