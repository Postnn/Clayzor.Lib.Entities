namespace Clayzor.Lib.Entities.Persons;

/// <summary>Подтверждённый ответ поиска банка; HasSwift отличает отсутствие поля от пустого SWIFT.</summary>
public sealed record JuridicalBankSelection(string? Bik, string? CorrespondentAccount, string? Swift, bool HasSwift)
{
    /// <summary>Признак наличия БИК в ответе поиска.</summary>
    public bool HasBik { get; init; } = true;
    /// <summary>Признак наличия корреспондентского счёта в ответе поиска.</summary>
    public bool HasCorrespondentAccount { get; init; } = true;

    /// <summary>Ответ поиска с явным указанием присутствующих банковских полей.</summary>
    public JuridicalBankSelection(string? Bik, string? CorrespondentAccount, string? Swift, bool HasSwift,
        bool HasBik, bool HasCorrespondentAccount) : this(Bik, CorrespondentAccount, Swift, HasSwift)
    {
        this.HasBik = HasBik;
        this.HasCorrespondentAccount = HasCorrespondentAccount;
    }
}

/// <summary>Поколение поиска банка, привязанное к режиму и территории.</summary>
public sealed record JuridicalBankSearchRequest(long Version, bool BankMode, int? TerritoryId);

/// <summary>Сохраняет ввод при смене банковского режима и отклоняет поздние ответы поиска.</summary>
public sealed class JuridicalBankSession
{
    private long _version;
    private bool _clearOnSave;

    /// <summary>Определяет банк по БИК или SWIFT.</summary>
    public static bool IsBank(JuridicalCardForSave card) =>
        !string.IsNullOrWhiteSpace(card.БИК) || !string.IsNullOrWhiteSpace(card.SWIFT);

    /// <summary>Меняет режим; подтверждённая очистка откладывается до формирования копии команды.</summary>
    public void SetMode(JuridicalCardForSave card, bool bankMode, bool clearConfirmed)
    {
        _version++;
        _clearOnSave = !bankMode && clearConfirmed;
    }

    /// <summary>Создаёт команду с очисткой четырёх полей только после явного подтверждения.</summary>
    public JuridicalCardForSave ForSave(JuridicalCardForSave card)
    {
        var copy = JuridicalPersonRules.ForSave(card, false);
        if (_clearOnSave) copy.БИК = copy.SWIFT = copy.КорСчет = copy.БИКРКЦ = "";
        return copy;
    }

    /// <summary>Инвалидирует ответы после смены территории.</summary>
    public void ChangeTerritory() => _version++;

    /// <summary>Начинает поиск для текущего режима и территории.</summary>
    public JuridicalBankSearchRequest Begin(bool bankMode, int? territoryId) => new(++_version, bankMode, territoryId);

    /// <summary>Применяет только актуальный ответ; БИК и счёт принимаются из поиска, отсутствующий SWIFT сохраняется.</summary>
    public bool Apply(JuridicalCardForSave card, JuridicalBankSearchRequest request, bool bankMode,
        int? territoryId, JuridicalBankSelection selection)
    {
        if (request.Version != _version || request.BankMode != bankMode || request.TerritoryId != territoryId || !bankMode)
            return false;
        if (selection.HasBik) card.БИК = selection.Bik ?? "";
        if (selection.HasCorrespondentAccount) card.КорСчет = selection.CorrespondentAccount ?? "";
        if (selection.HasSwift) card.SWIFT = selection.Swift ?? "";
        return true;
    }

    /// <summary>Проверяет банковские лимиты и обязательные поля нового/существующего ЮЛ.</summary>
    public static IReadOnlyList<string> Validate(JuridicalCardForSave card, bool creating, int typeCount,
        int responsibleCount)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(card.Кличка)) errors.Add("Укажите псевдоним юридического лица.");
        if (creating && card.КодТерритории is not > 0) errors.Add("Укажите страну регистрации.");
        if (creating && typeCount == 0) errors.Add("Укажите хотя бы один тип лица.");
        if (responsibleCount == 0) errors.Add("Укажите ответственного сотрудника.");
        Length(errors, card.БИК, 15, "БИК");
        Length(errors, card.SWIFT, 15, "SWIFT");
        Length(errors, card.КорСчет, 20, "Корреспондентский счёт");
        Length(errors, card.БИКРКЦ, 9, "БИК РКЦ");
        if (creating) errors.AddRange(JuridicalPersonRules.Validate(card, false));
        return errors;
    }

    private static void Length(ICollection<string> errors, string? value, int maximum, string label)
    {
        if (value?.Length > maximum) errors.Add($"{label}: допустимо не более {maximum} символов.");
    }
}
