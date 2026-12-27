using Clayzor.Lib.Entities.Inventory;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Проверки реквизитов ЮЛ и преобразование редактируемого периода в команду InsUpd.</summary>
public static class JuridicalPersonRules
{
    private static readonly DateTime MinDate = new(1980, 1, 1);
    private static readonly DateTime MaxDate = new(2050, 1, 1);

    /// <summary>Проверяет имена, латиницу, длины, ОПФ по стране и календарный период.</summary>
    public static IReadOnlyList<string> Validate(JuridicalCardForSave card, bool standalone)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(card.КраткоеНазваниеРус) && string.IsNullOrWhiteSpace(card.КраткоеНазваниеЛат))
            errors.Add("Укажите краткое название на русском или латинице.");
        if (card.КраткоеНазваниеРус?.Contains("...", StringComparison.Ordinal) == true)
            errors.Add("Краткое русское название не должно содержать заполнитель «...».");
        Length(errors, card.КраткоеНазваниеРус, 200, "Краткое русское название");
        Length(errors, card.КраткоеНазваниеРусРП, 200, "Краткое название в родительном падеже");
        Length(errors, card.КраткоеНазваниеЛат, 200, "Краткое латинское название");
        Length(errors, card.ПолноеНазвание, 300, "Полное название");
        Length(errors, card.АдресЮридический, 300, "Юридический адрес");
        Length(errors, card.АдресЮридическийЛат, 300, "Юридический адрес в латинице");
        Length(errors, card.ОКОНХ, 5, "ОКОНХ");
        Length(errors, card.ОКВЭД, 8, "ОКВЭД");
        Length(errors, card.КПП, 20, "КПП");
        Length(errors, card.КодЖД, 35, "Код ЖД");
        if (!OnlyAscii(card.КраткоеНазваниеЛат) || !OnlyAscii(card.АдресЮридическийЛат))
            errors.Add("Латинские поля не должны содержать кириллицу или другие не-ASCII символы.");
        if (card.КодОргПравФормы.HasValue && string.IsNullOrWhiteSpace(card.ПолноеНазвание))
            errors.Add("При выбранной ОПФ укажите полное название.");
        var from = card.От?.Date ?? MinDate;
        var to = card.До?.Date ?? MaxDate.AddDays(-1);
        if (from < MinDate || from >= MaxDate || to < MinDate || to >= MaxDate || from > to)
            errors.Add("Проверьте период действия реквизитов.");
        if (standalone && card.КодТерритории != (int)Территории.Российская_Федерация &&
            (card.КодОргПравФормы.HasValue || !string.IsNullOrEmpty(card.ОКОНХ) ||
             !string.IsNullOrEmpty(card.ОКВЭД) || !string.IsNullOrEmpty(card.КПП)))
            errors.Add("ОПФ, ОКОНХ, ОКВЭД и КПП в отдельной записи доступны только для России.");
        if (standalone && card.КодТерритории is not ((int)Территории.Российская_Федерация) and
            not ((int)Территории.Казахстан) && !string.IsNullOrEmpty(card.ПолноеНазвание))
            errors.Add("Полное название в отдельной записи доступно только для России и Казахстана.");
        return errors;
    }

    /// <summary>У существующей версии сохраняет ранее записанные поля другой страны только без изменений.</summary>
    public static IReadOnlyList<string> ValidateVersion(JuridicalCardForSave card, JuridicalCardForSave original)
    {
        if (card.WhatDo != SaveAction.РедактироватьКарточку || original.WhatDo != card.WhatDo ||
            card.КодКарточки <= 0 || card.КодКарточки != original.КодКарточки ||
            card.КодЛица != original.КодЛица || card.КодТерритории != original.КодТерритории)
            return ["Изменился владелец или версия реквизитов. Перечитайте форму."];

        var errors = Validate(card, false).ToList();
        if (card.КодТерритории != (int)Территории.Российская_Федерация &&
            (card.КодОргПравФормы != original.КодОргПравФормы || card.ОКОНХ != original.ОКОНХ ||
             card.ОКВЭД != original.ОКВЭД || card.КПП != original.КПП))
            errors.Add("ОПФ, ОКОНХ, ОКВЭД и КПП можно изменять только для России.");
        if (card.КодТерритории is not ((int)Территории.Российская_Федерация) and not ((int)Территории.Казахстан) &&
            card.ПолноеНазвание != original.ПолноеНазвание)
            errors.Add("Полное название можно изменять только для России и Казахстана.");
        return errors;
    }

    /// <summary>Создаёт независимую редактируемую копию реквизитов.</summary>
    public static JuridicalCardForSave Clone(JuridicalCardForSave card) =>
        (JuridicalCardForSave)card.WithAction(card.WhatDo);

    /// <summary>Создаёт команду с исключительной датой окончания и применяет ограничения отдельной записи.</summary>
    public static JuridicalCardForSave ForSave(JuridicalCardForSave card, bool standalone)
    {
        var copy = (JuridicalCardForSave)card.WithAction(card.WhatDo);
        copy.От = card.От?.Date ?? MinDate;
        copy.До = card.До is { } to && to.Date < MaxDate ? to.Date.AddDays(1) : MaxDate;
        if (!standalone) return copy;
        if (copy.КодТерритории != (int)Территории.Российская_Федерация)
        {
            copy.КодОргПравФормы = null;
            copy.ОКОНХ = "";
            copy.ОКВЭД = "";
            copy.КПП = "";
        }
        if (copy.КодТерритории is not ((int)Территории.Российская_Федерация) and
            not ((int)Территории.Казахстан)) copy.ПолноеНазвание = "";
        return copy;
    }

    /// <summary>Заменяет только ранее автоматически установленный префикс в начале названия.</summary>
    public static string? ChangeAutomaticPrefix(string? value, string automaticPrefix, string? newPrefix)
    {
        var current = value ?? "";
        if (automaticPrefix.Length > 0)
        {
            if (!current.StartsWith(automaticPrefix, StringComparison.Ordinal)) return value;
            current = current[automaticPrefix.Length..];
        }
        return (newPrefix ?? "") + current;
    }

    private static bool OnlyAscii(string? value) => string.IsNullOrEmpty(value) || value.All(char.IsAscii);

    private static void Length(ICollection<string> errors, string? value, int maximum, string label)
    {
        if (value?.Length > maximum) errors.Add($"{label}: допустимо не более {maximum} символов.");
    }
}
