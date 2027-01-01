using System.Data;
using System.Data.Common;
using Clayzor.Lib.DALC;
using Dapper;

namespace Clayzor.Lib.Entities.Transactions;

/// <summary>Вход приоритета типа платежа из конкретного документа.</summary>
public sealed record PaymentTypeContext
{
    /// <summary>Тип документа-источника.</summary>
    public int DocumentTypeId { get; init; }
    /// <summary>Тип договора платежа.</summary>
    public int? ContractTypeId { get; init; }
    /// <summary>Лицо 1 документа.</summary>
    public int? PersonBeforeId { get; init; }
    /// <summary>Лицо 2 документа.</summary>
    public int? PersonAfterId { get; init; }
    /// <summary>У лица 2 есть БИК или SWIFT.</summary>
    public bool BankAfter { get; init; }
    /// <summary>У лица 1 есть БИК или SWIFT.</summary>
    public bool BankBefore { get; init; }
}

/// <summary>Предлагаемый пользователю тип операции.</summary>
public sealed record TransactionTypeChoice(int Id, string Name);

/// <summary>Дубликаты и порядок выбора типа при явном создании по документу.</summary>
public static class TransactionCreationRules
{
    /// <summary>Возвращает коды существующих операций по подтверждению, исключая свой ID.</summary>
    public static async Task<IReadOnlyList<int>> DuplicatesAsync(DbManager documents, int documentId,
        int excludeId = 0, CancellationToken token = default)
    {
        if (documentId <= 0 || excludeId < 0) return [];
        var rows = await documents.QueryRequiredAsync<int>(SQLQueries.SELECT_ДубликатыФинансовойОперации,
            new { DocumentId = documentId, ExcludeId = excludeId }, token);
        return rows.ToArray();
    }

    internal static async Task<IReadOnlyList<int>> DuplicatesAsync(DbConnection documents, DbTransaction transaction,
        int documentId, int excludeId, CancellationToken token)
    {
        if (documentId <= 0 || excludeId < 0) return [];
        var rows = await documents.QueryAsync<int>(new CommandDefinition(
            SQLQueries.SELECT_ДубликатыФинансовойОперацииДляЗаписи,
            new { DocumentId = documentId, ExcludeId = excludeId }, transaction,
            commandType: CommandType.Text, cancellationToken: token));
        return rows.ToArray();
    }

    /// <summary>Сохраняет порядок правил 2066/2259/2339; остальные документы не открывают выбор.</summary>
    public static IReadOnlyList<TransactionTypeChoice> PaymentTypes(PaymentTypeContext context)
    {
        if (context.DocumentTypeId is not ((int)ТипыДокументов.Платёжное_поручение or
            (int)ТипыДокументов.SWIFT or (int)ТипыДокументов.Мемориальный_ордер)) return [];
        if (context.ContractTypeId is (int)ТипыДокументов.Договор_займа or (int)ТипыДокументов.Договор_кредита)
            return [Choice(ТипыТранзакций.Заём, "Заём"), Choice(ТипыТранзакций.Оплата_процентов, "Проценты")];
        if (context.ContractTypeId == (int)ТипыДокументов.Агентский_договор)
            return [Choice(ТипыТранзакций.Оплата_за_агентское_вознаграждение, "Выплата агентского вознаграждения"),
                Choice(ТипыТранзакций.Оплата_агентом_перевыставленных_услуг_принципалу, "За перевыставляемые услуги")];
        if (Nullable.Equals(context.PersonBeforeId, context.PersonAfterId))
            return [Choice(ТипыТранзакций.Перемещение_между_счетами, "Перемещение денежных средств между р./с. компании")];
        if (context.BankAfter)
            return [Choice(ТипыТранзакций.Конвертация, "Конверсионная операция"),
                Choice(ТипыТранзакций.Комиссия, "Банковская комиссия"), Choice(ТипыТранзакций.Оплата, "Оплата за реализацию"),
                Choice(ТипыТранзакций.Оплата_процентов, "Оплата % по займам и кредитам")];
        if (context.BankBefore)
            return [Choice(ТипыТранзакций.Конвертация, "Конверсионная операция"),
                Choice(ТипыТранзакций.Оплата, "Оплата за реализацию"),
                Choice(ТипыТранзакций.Оплата_процентов, "Оплата % по займам и кредитам")];
        return [Choice(ТипыТранзакций.Оплата, "Оплата за реализацию"),
            Choice(ТипыТранзакций.Оплата_процентов, "Оплата % по займам и кредитам")];
    }

    private static TransactionTypeChoice Choice(ТипыТранзакций id, string name) => new((int)id, name);
}
