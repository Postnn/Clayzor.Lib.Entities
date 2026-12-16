namespace Clayzor.Lib.Entities.Persons;

/// <summary>Доступные решения при отмене редактирования.</summary>
public sealed record PersonCancelChoices(bool Prompt, bool Close, bool Reread, bool Continue);

/// <summary>Состояние одного редактора без общих данных между окнами.</summary>
public sealed class PersonEditorSession
{
    /// <summary>Принятый исходный текст.</summary>
    public string OriginalText { get; private set; } = "";
    /// <summary>Текущий ввод, включая непринятые символы.</summary>
    public string InputText { get; private set; } = "";
    /// <summary>Последнее перечитывание завершилось ошибкой.</summary>
    public bool RereadFailed { get; private set; }
    /// <summary>Есть несохранённый или непринятый ввод.</summary>
    public bool HasUnacceptedInput { get; private set; }

    /// <summary>Фиксирует пользовательский ввод без сохранения.</summary>
    public void Edit(string? text, bool unaccepted = false)
    {
        InputText = text ?? "";
        HasUnacceptedInput = unaccepted;
    }

    /// <summary>Закрыть, перечитать и продолжить доступны как отдельные решения.</summary>
    public PersonCancelChoices CancelChoices()
    {
        var changed = InputText != OriginalText || HasUnacceptedInput;
        return new(changed, true, true, true);
    }

    /// <summary>Обновляет состояние только после успешного чтения; при ошибке ввод сохраняется.</summary>
    public async Task<bool> RereadAsync(Func<Task<string>> read, CancellationToken cancellationToken = default)
    {
        try
        {
            var text = await read();
            cancellationToken.ThrowIfCancellationRequested();
            OriginalText = text;
            InputText = text;
            HasUnacceptedInput = false;
            RereadFailed = false;
            return true;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            RereadFailed = true;
            return false;
        }
    }
}

/// <summary>Поддерживаемый язык интерфейса Persons.</summary>
public enum PersonInterfaceLanguage
{
    /// <summary>Русский.</summary>
    Russian,
    /// <summary>Эстонский.</summary>
    Estonian,
    /// <summary>Нейтральная культура.</summary>
    Neutral
}

/// <summary>Нормализация языка сотрудника без изменения технических форматов.</summary>
public static class PersonInterfaceCulture
{
    /// <summary>Возвращает русский по умолчанию, эстонский по et и нейтральный режим для прочих значений.</summary>
    public static PersonInterfaceLanguage Resolve(string? language) => language?.Trim() switch
    {
        null or "" or "ru" or "ru-RU" => PersonInterfaceLanguage.Russian,
        "et" or "et-EE" => PersonInterfaceLanguage.Estonian,
        _ => PersonInterfaceLanguage.Neutral
    };
}
