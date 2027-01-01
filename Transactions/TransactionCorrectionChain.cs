using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Entities.Transactions;

/// <summary>Узел связей корректировки без финансовых данных.</summary>
public sealed record CorrectionNode
{
    /// <summary>Код документа.</summary>
    public int Id { get; init; }
    /// <summary>Тип документа.</summary>
    public int TypeId { get; init; }
    /// <summary>Корректируемые предшественники.</summary>
    public IReadOnlyList<int> Previous { get; init; } = [];
    /// <summary>Корректирующие потомки.</summary>
    public IReadOnlyList<int> Next { get; init; } = [];
}

/// <summary>Проверенная полная цепочка от первого к последнему документу.</summary>
public sealed record CorrectionChainResult
{
    /// <summary>Коды в порядке документов.</summary>
    public IReadOnlyList<int> Ids { get; init; } = [];
    /// <summary>Есть предшественник или потомок.</summary>
    public bool RequiresCorrection => Ids.Count > 1;
}

/// <summary>Единый обход цепочки корректировок с fail-closed проверками.</summary>
public static class CorrectionChain
{
    /// <summary>Читает обе стороны и отклоняет цикл, обрыв, ветвление и смену типа.</summary>
    public static async Task<CorrectionChainResult> TraverseAsync(int id, int expectedType,
        Func<int, CancellationToken, Task<CorrectionNode?>> read, CancellationToken token = default)
    {
        if (id <= 0 || expectedType <= 0) throw new FormatException("Некорректный вход цепочки.");
        var visited = new HashSet<int>();
        var nodes = new Dictionary<int, CorrectionNode>();
        var pending = new Queue<int>();
        pending.Enqueue(id);
        while (pending.Count > 0)
        {
            var nodeId = pending.Dequeue();
            if (visited.Contains(nodeId)) continue;
            var node = await Node(nodeId, expectedType, read, visited, token);
            if (node.Previous.Count != node.Previous.Distinct().Count() ||
                node.Next.Count != node.Next.Distinct().Count())
                throw new FormatException("Повторяющаяся связь корректировки неоднозначна.");
            if (node.Previous.Count > 1 || node.Next.Count > 1)
                throw new FormatException("Ветвление цепочки корректировок запрещено.");
            nodes.Add(node.Id, node);
            if (nodes.Count > 100) throw new FormatException("Цепочка корректировок превышает 100 документов.");
            foreach (var linked in node.Previous.Concat(node.Next))
                if (!visited.Contains(linked)) pending.Enqueue(linked);
        }
        foreach (var node in nodes.Values)
        {
            if (node.Previous.Any(previous => !nodes.TryGetValue(previous, out var parent) || !parent.Next.Contains(node.Id)) ||
                node.Next.Any(next => !nodes.TryGetValue(next, out var child) || !child.Previous.Contains(node.Id)))
                throw new FormatException("Связи цепочки корректировок не взаимны.");
        }
        var heads = nodes.Values.Where(x => x.Previous.Count == 0).ToArray();
        if (heads.Length != 1) throw new FormatException("Цепочка корректировок не имеет единственного начала.");
        var ids = new List<int>();
        var current = heads[0];
        while (true)
        {
            ids.Add(current.Id);
            if (current.Next.Count == 0) break;
            current = nodes[current.Next[0]];
        }
        if (ids.Count != nodes.Count) throw new FormatException("Обнаружен цикл или обрыв корректировок.");
        return new() { Ids = ids };
    }

    private static async Task<CorrectionNode> Node(int id, int expectedType,
        Func<int, CancellationToken, Task<CorrectionNode?>> read, HashSet<int> visited, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!visited.Add(id)) throw new FormatException("Обнаружен цикл корректировок.");
        var node = await read(id, token) ?? throw new FormatException("Цепочка корректировок содержит недоступный узел.");
        if (node.Id != id || node.TypeId != expectedType)
            throw new FormatException("Цепочка корректировок меняет тип документа.");
        return node;
    }
}

public static partial class TransactionFill
{
    /// <summary>Читает полную цепочку акта или ТТН по полю 1750 до расчёта и согласия.</summary>
    public static Task<CorrectionChainResult> ReadCorrectionChainAsync(DbManager documents, int id,
        int expectedType, CancellationToken token = default) =>
        CorrectionChain.TraverseAsync(id, expectedType, async (nodeId, ct) =>
        {
            var source = await ReadSource(documents, nodeId, ct);
            var field = expectedType == (int)ТипыДокументов.ТТН ? 1744 : 1750;
            return new CorrectionNode
            {
                Id = source.Id,
                TypeId = source.TypeId,
                Previous = source.Links.Where(x => x.ChildId == source.Id && x.FieldId == field)
                    .Select(x => x.BasisId).ToArray(),
                Next = source.Links.Where(x => x.BasisId == source.Id && x.FieldId == field)
                    .Select(x => x.ChildId).ToArray()
            };
        }, token);
}
