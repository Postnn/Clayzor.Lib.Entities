using System.ComponentModel.DataAnnotations.Schema;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.MedicalTests;

namespace Clayzor.Lib.Entities.Transactions;

/// <summary>Поле документа финансовой операции.</summary>
public enum TransactionDocumentKind
{
    /// <summary>Основание.</summary>
    Basis = 1,
    /// <summary>Подтверждение.</summary>
    Proof = 2,
    /// <summary>Договор.</summary>
    Contract = 3,
    /// <summary>Приложение к договору.</summary>
    Annex = 4
}

/// <summary>Полный изменяемый контекст подбора документа.</summary>
public sealed record TransactionDocumentScope
{
    /// <summary>Назначение документа.</summary>
    public TransactionDocumentKind Kind { get; init; }
    /// <summary>Конкретный тип операции.</summary>
    public int? TransactionTypeId { get; init; }
    /// <summary>Лицо ДО.</summary>
    public int? PersonBeforeId { get; init; }
    /// <summary>Лицо ПОСЛЕ.</summary>
    public int? PersonAfterId { get; init; }
    /// <summary>Договор для непосредственного приложения.</summary>
    public int? ContractDocumentId { get; init; }
}

/// <summary>Документ с типом и суммой для списка основания.</summary>
public sealed class TransactionDocumentLookup : ILookupEntity
{
    static TransactionDocumentLookup() => DapperColumnMapper.RegisterColumnMap<TransactionDocumentLookup>();

    /// <summary>Идентификатор документа.</summary>
    [Column(DocumentLookupColumns.КодДокумента)]
    public int Id { get; set; }
    /// <summary>Название документа.</summary>
    [Column(DocumentLookupColumns.НазваниеДокумента)]
    public string Name { get; set; } = "";
    /// <summary>Номер документа.</summary>
    [Column(DocumentLookupColumns.НомерДокумента)]
    public string? Number { get; set; }
    /// <summary>Дата документа.</summary>
    [Column(DocumentLookupColumns.ДатаДокумента)]
    public DateTime? Date { get; set; }
    /// <summary>Составная подпись документа.</summary>
    public string DisplayName => $"{Name}{(string.IsNullOrWhiteSpace(Number) ? "" : $" №{Number}")}" +
        (Date is null ? "" : $" от {Date:dd.MM.yyyy}");
    /// <summary>Фактический тип документа.</summary>
    public int TypeId { get; set; }
    /// <summary>Money1 электронной формы.</summary>
    public decimal? Money { get; set; }
    /// <summary>Символ ресурса 1, затем ресурса 2.</summary>
    public string CurrencySymbol { get; set; } = "";
    /// <summary>Подпись списка с суммой и валютой.</summary>
    public string TransactionDisplayName => Money.HasValue
        ? $"{DisplayName} · {Money.Value:N2} {CurrencySymbol}" : DisplayName;
}

/// <summary>Параметризованный подбор документов по правилам legacy finop.</summary>
public static class TransactionDocuments
{
    /// <summary>Выполняет поиск или восстановление по ID с одинаковым контекстом.</summary>
    public static async Task<IReadOnlyList<TransactionDocumentLookup>> SearchAsync(DbManager documents,
        TransactionDocumentScope scope, string? search, int id, int limitPlusOne, CancellationToken token = default)
    {
        if (!Enum.IsDefined(scope.Kind) || scope.PersonBeforeId <= 0 || scope.PersonAfterId <= 0 ||
            scope.ContractDocumentId <= 0 || scope.TransactionTypeId < 0 || id < 0 || limitPlusOne is < 1 or > 501)
            throw new FormatException("Некорректный контекст подбора документа.");
        var completed = scope.Kind is TransactionDocumentKind.Basis or TransactionDocumentKind.Proof &&
            scope.TransactionTypeId is (int)ТипыТранзакций.Оплата or (int)ТипыТранзакций.Реализация;
        var rows = await documents.QueryRequiredAsync<TransactionDocumentLookup>(
            SQLQueries.SELECT_ДокументыФинансовойОперации, new
            {
                Id = id,
                Search = search?.Trim() ?? "",
                scope.PersonBeforeId,
                scope.PersonAfterId,
                scope.ContractDocumentId,
                scope.TransactionTypeId,
                Kind = (int)scope.Kind,
                RequireCompleted = completed ? 1 : 0,
                LimitPlusOne = limitPlusOne
            }, token);
        token.ThrowIfCancellationRequested();
        return rows.ToArray();
    }
}
