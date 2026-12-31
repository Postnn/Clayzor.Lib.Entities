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
        var ids = new List<int>();
        var current = await Node(id, expectedType, read, visited, token);
        ids.Add(current.Id);
        var origin = current;
        while (current.Previous.Distinct().ToArray() is { Length: > 0 } previous)
        {
            if (previous.Length > 1) throw new FormatException("Ветвление корректируемых документов запрещено.");
            current = await Node(previous[0], expectedType, read, visited, token);
            ids.Insert(0, current.Id);
        }
        current = origin;
        while (current.Next.Distinct().ToArray() is { Length: > 0 } next)
        {
            if (next.Length > 1) throw new FormatException("Ветвление корректирующих документов запрещено.");
            current = await Node(next[0], expectedType, read, visited, token);
            ids.Add(current.Id);
        }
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
                    .Select(x => x.BasisId).Distinct().ToArray(),
                Next = source.Links.Where(x => x.BasisId == source.Id && x.FieldId == field)
                    .Select(x => x.ChildId).Distinct().ToArray()
            };
        }, token);
}
