namespace Clayzor.Lib.Entities.Persons;

/// <summary>Не позволяет повторить запись, если commit или rollback не подтвердил исход операции.</summary>
public sealed class PersonSaveUnknownOutcomeException : Exception
{
    /// <summary>Сохраняет исходную ошибку операции и отдельную ошибку отката.</summary>
    public PersonSaveUnknownOutcomeException(string stage, Exception operationException, Exception? rollbackException = null)
        : base("Исход записи лица неизвестен. Повторная бизнес-команда запрещена.", operationException)
    {
        Stage = stage;
        RollbackException = rollbackException;
    }

    /// <summary>Этап с неподтверждённым исходом: Commit или Rollback.</summary>
    public string Stage { get; }

    /// <summary>Ошибка отката, не скрывающая исходную ошибку в InnerException.</summary>
    public Exception? RollbackException { get; }
}
