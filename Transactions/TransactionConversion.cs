using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Entities.Transactions;

/// <summary>Не удалось определить рублёвую сумму по курсу на дату операции.</summary>
public sealed class TransactionRateUnavailableException(DateTime date)
    : Exception($"Невозможно определить рублёвую сумму финансовой операции на дату {date:dd.MM.yyyy}.")
{
    /// <summary>Дата, для которой отсутствует курс.</summary>
    public DateTime Date { get; } = date;
}

/// <summary>Расчёт производной рублёвой суммы без записи.</summary>
public static class TransactionConversion
{
    /// <summary>Использует ресурс для группы 1 и валюту для остальных групп.</summary>
    public static async Task<decimal?> ToRubAsync(DbManager resources, int? groupId, int? currencyId,
        int? resourceId, decimal? amount, DateTime? date, CancellationToken token = default,
        bool allowEmptyCentralBankCode = true)
    {
        var source = groupId == 1 ? resourceId : currencyId;
        if (source is null || amount is null || date is null) return null;
        if (source == (int)Валюты.Рубль) return amount;
        var converted = (await resources.QueryRequiredAsync<decimal?>(SQLQueries.SELECT_КонвертацияВРубли, new
        {
            Source = source.Value,
            Destination = (int)Валюты.Рубль,
            Amount = amount.Value,
            Date = date.Value
        }, token)).SingleOrDefault();
        token.ThrowIfCancellationRequested();
        if (converted is not null && converted != -1) return converted;
        if (!allowEmptyCentralBankCode) throw new TransactionRateUnavailableException(date.Value);
        var codes = (await resources.QueryRequiredAsync<string>(SQLQueries.SELECT_КодЦБРФВалюты,
            new { Source = source.Value }, token)).ToArray();
        if (codes.Length == 1 && string.IsNullOrEmpty(codes[0])) return 0;
        throw new TransactionRateUnavailableException(date.Value);
    }
}
