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
        await directory.Read(currentUser.Id, ProjectArea.Full, ProjectRead.Selected, cancellationToken,
            ids: ids.Distinct().ToArray());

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
                    break;
                case TransactionFilterNode.Special special:
                    Add(special.Condition.Project);
                    Add(special.Condition.OtherProject);
                    if (special.Condition.Kind is TransactionSpecialKind.Project or
                        TransactionSpecialKind.DifferentProjects or TransactionSpecialKind.CrossProjects)
                        projectFields = true;
                    break;
            }
        }

        void Add(TransactionProjectSpec? project)
        {
            if (project?.Id is int id) ids.Add(id);
        }
    }
}
