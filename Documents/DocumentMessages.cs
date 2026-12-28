using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Entities.Documents;

/// <summary>Содержимое сообщения для статической печати. Процедура определяет доступный набор.</summary>
public sealed class DocumentMessage
{
    /// <summary>Текст без разметки.</summary>
    public string Сообщение { get; set; }="";
    /// <summary>Отправитель.</summary>
    public string Отправитель { get; set; }="";
    /// <summary>Адресаты.</summary>
    public string Получатели { get; set; }="";
    /// <summary>Дата отправки в UTC.</summary>
    public DateTime? Отправлено { get; set; }
}

/// <summary>Отдельное чтение запрошенной переписки, без изменения признака прочтения.</summary>
public interface IDocumentMessages
{
    /// <summary>Читает данные для указанного документа в порядке процедуры.</summary>
    Task<IReadOnlyList<DocumentMessage>> ReadAsync(int id,CancellationToken ct);
}

/// <summary>Получает только сообщения, которые вернула база под действующим сотрудником.</summary>
public sealed class SqlDocumentMessages(DocumentSources sources) : IDocumentMessages
{
    /// <inheritdoc/>
    public async Task<IReadOnlyList<DocumentMessage>> ReadAsync(int id,CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(id);
        await sources.Actor.CurrentAsync(ct);
        return (await sources.Archive.QueryRequiredStoredProcAsync<DocumentMessage>(
            SQLQueries.SP_DocumentMessages,new { КодДокумента=id },ct)).ToArray();
    }
}
