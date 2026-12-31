using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Entities.Transactions;

/// <summary>Тип финансовой операции.</summary>
public sealed record TransactionTypeInfo
{
    /// <summary>Код типа.</summary>
    public int Id { get; init; }
    /// <summary>Название типа.</summary>
    public string Name { get; init; } = "";
    /// <summary>Группа типа.</summary>
    public int GroupId { get; init; }
}

/// <summary>Валюта из справочника ресурсов.</summary>
public sealed record TransactionCurrencyInfo
{
    /// <summary>Код валюты и ресурса.</summary>
    public int Id { get; init; }
    /// <summary>Название.</summary>
    public string Name { get; init; } = "";
    /// <summary>Отображаемый символ из колонки SymbolRus.</summary>
    public string SymbolRus { get; init; } = "";
    /// <summary>Единый символ для UI валюты.</summary>
    public string Symbol => SymbolRus;
}

/// <summary>Финансовый тип документа для подтверждений.</summary>
public sealed record TransactionDocumentTypeInfo
{
    /// <summary>Код типа документа.</summary>
    public int Id { get; init; }
    /// <summary>Название типа документа.</summary>
    public string Name { get; init; } = "";
}

/// <summary>Короткие справочники, необходимые поиску и редактору операций.</summary>
public static class TransactionCatalog
{
    /// <summary>Читает типы операций и финансовые типы документов на DS_doc.</summary>
    public static async Task<(TransactionTypeInfo[] Types, TransactionDocumentTypeInfo[] DocumentTypes)> ReadDocumentsAsync(
        DbManager documents, CancellationToken cancellationToken = default)
    {
        var types = (await documents.QueryRequiredAsync<TransactionTypeInfo>(SQLQueries.SELECT_ТипыФинансовыхОпераций,
            null, cancellationToken)).ToArray();
        var documentTypes = (await documents.QueryRequiredAsync<TransactionDocumentTypeInfo>(
            SQLQueries.SELECT_ФинансовыеТипыДокументов, null, cancellationToken)).ToArray();
        return (types, documentTypes);
    }

    /// <summary>Читает валюты через DS_resource и добавляет УЕ=0 отдельно от NULL.</summary>
    public static async Task<TransactionCurrencyInfo[]> ReadCurrenciesAsync(DbManager resources,
        CancellationToken cancellationToken = default)
    {
        var rows = (await resources.QueryRequiredAsync<TransactionCurrencyInfo>(SQLQueries.SELECT_ServiceCurrencies,
            null, cancellationToken)).ToArray();
        return rows.Prepend(new TransactionCurrencyInfo { Id = 0, Name = "УЕ", SymbolRus = "у.е." }).ToArray();
    }
}
