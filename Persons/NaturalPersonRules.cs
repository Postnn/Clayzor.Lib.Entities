namespace Clayzor.Lib.Entities.Persons;

/// <summary>Групповая валидаторская логика и варианты псевдонима физлица.</summary>
public static class NaturalPersonRules
{
    private static readonly DateTime MinDate = new(1980, 1, 1);
    private static readonly DateTime MaxDate = new(2050, 1, 1);

    /// <summary>Проверяет группу имени/фамилии, пол, перевод при работодателе и обязательные назначения.</summary>
    public static IReadOnlyList<string> Validate(IndividualCardForSave card, bool creating, int? employerId,
        int typeCount, int responsibleCount)
    {
        var errors = new List<string>();
        if (!ValidEditor(card)) errors.Add("Проверьте коды, псевдоним и период карточки.");
        var checkNames = creating || card.WhatDo != SaveAction.РедактироватьЛицо;
        if (checkNames && string.IsNullOrWhiteSpace(card.ФамилияРус) && string.IsNullOrWhiteSpace(card.ИмяРус) &&
            string.IsNullOrWhiteSpace(card.ФамилияЛат) && string.IsNullOrWhiteSpace(card.ИмяЛат))
            errors.Add("Укажите имя или фамилию хотя бы на одном языке.");
        if (checkNames && card.Пол is null) errors.Add("Укажите пол.");
        if (checkNames && !HasOnlyLatin(card.ИмяЛат) || checkNames && !HasOnlyLatin(card.ФамилияЛат))
            errors.Add("Имя и фамилия в латинице не должны содержать кириллицу или другие не-ASCII символы.");
        if (creating && responsibleCount == 0) errors.Add("Укажите ответственного сотрудника.");
        if (creating && card.КодОргПравФормы == (int)ОргПравФормы.Индивидуальный_предприниматель && typeCount == 0)
            errors.Add("Для индивидуального предпринимателя укажите хотя бы один тип лица.");
        if (employerId is > 0)
        {
            if (NeedsTranslation(card.ФамилияРус, card.ФамилияЛат) || NeedsTranslation(card.ИмяРус, card.ИмяЛат) ||
                NeedsTranslation(card.ОтчествоРус, card.ОтчествоЛат))
                errors.Add("Для работодателя заполните латинские варианты всех русских частей имени.");
        }
        return errors;
    }

    /// <summary>Сохраняет один префикс ИП при переходах на ОПФ 91 и обратно.</summary>
    public static string? ChangeIncorporationForm(string? nickname, int? oldForm, int? newForm)
    {
        var ip = (int)ОргПравФормы.Индивидуальный_предприниматель;
        if (oldForm == newForm) return nickname;
        if (newForm == ip) return string.IsNullOrWhiteSpace(nickname) ? nickname :
            nickname.StartsWith("ИП ", StringComparison.Ordinal) ? nickname : "ИП " + nickname;
        if (oldForm == ip && nickname?.StartsWith("ИП ", StringComparison.Ordinal) == true) return nickname[3..];
        return nickname;
    }

    /// <summary>Применяет явную смену ОПФ и очищает только несовместимые с новой формой коды.</summary>
    public static void ChangeIncorporationForm(IndividualCardForSave card, int? newForm)
    {
        var oldForm = card.КодОргПравФормы;
        if (oldForm == newForm) return;
        card.Кличка = ChangeIncorporationForm(card.Кличка, oldForm, newForm);
        card.КодОргПравФормы = newForm;
        if (newForm is null)
        {
            card.ОКОНХ = "";
            card.ОКВЭД = "";
            card.КПП = "";
            card.КодЖД = "";
            return;
        }
        if (newForm == (int)ОргПравФормы.Глава_крестьянского_фермерского_хозяйства)
        {
            card.ОКОНХ = "";
            card.КодЖД = "";
        }
        if (newForm is (int)ОргПравФормы.Адвокат_учредивший_адвокатский_кабинет
            or (int)ОргПравФормы.Нотариус_занимающийся_частной_практикой)
        {
            card.ОКОНХ = "";
            card.ОГРН = "";
            card.ОКПО = "";
            card.ОКВЭД = "";
            card.КПП = "";
            card.КодЖД = "";
        }
    }

    /// <summary>Разбирает text на фамилию, имя и отчество; лишние части остаются в отчестве для уточнения.</summary>
    public static (string Last, string First, string Middle) ParseNameText(string? text)
    {
        var parts = (text ?? "").Split(' ', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return (parts.ElementAtOrDefault(0) ?? "", parts.ElementAtOrDefault(1) ?? "",
            parts.Length > 2 ? string.Join(' ', parts.Skip(2)) : "");
    }

    /// <summary>Строит прямой/обратный порядок, инициалы и Anna I. для RU/Lat без повторов и с одним ИП.</summary>
    public static IReadOnlyList<string> NicknameVariants(IndividualCardForSave card)
    {
        var prefix = card.КодОргПравФормы == (int)ОргПравФормы.Индивидуальный_предприниматель ? "ИП " : "";
        return Variants(card.ФамилияРус, card.ИмяРус, card.ОтчествоРус, false)
            .Concat(Variants(card.ФамилияЛат, card.ИмяЛат, card.ОтчествоЛат, true))
            .Select(value => prefix + value).Distinct(StringComparer.Ordinal).ToArray();
    }

    private static IReadOnlyList<string> Variants(string? lastValue, string? firstValue, string? middleValue, bool latin)
    {
        var last = Normalize(lastValue);
        var first = Normalize(firstValue);
        var middle = Normalize(middleValue);
        var combinations = new List<string>();
        if (first.Length > 0 && middle.Length > 0)
        {
            combinations.Add(first + " " + middle);
            if (first.Length > 1 && middle.Length > 1)
            {
                combinations.Add(Initial(first) + " " + Initial(middle));
                if (latin) combinations.Add(first + " " + Initial(middle));
            }
        }
        else if (first.Length > 0)
        {
            combinations.Add(first);
            if (first.Length > 1) combinations.Add(Initial(first));
        }
        if (last.Length == 0) return combinations;
        if (combinations.Count == 0) return [last];
        return combinations.SelectMany(value => new[] { last + " " + value, value + " " + last }).ToArray();
    }

    private static string Normalize(string? value) => string.Join(' ',
        (value ?? "").Split(' ', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));

    private static string Initial(string value) => char.ToUpperInvariant(value[0]) + ".";

    /// <summary>Создаёт независимый снимок полей Natural без преобразования дат.</summary>
    public static IndividualCardForSave Clone(IndividualCardForSave card) =>
        (IndividualCardForSave)card.WithAction(card.WhatDo);

    /// <summary>Создаёт команду P28 с исключительной До, не изменяя редактируемый снимок формы.</summary>
    public static IndividualCardForSave ForSave(IndividualCardForSave card)
    {
        var copy = Clone(card);
        copy.От = card.От?.Date ?? new DateTime(1980, 1, 1);
        copy.До = card.До is { } to && to.Date < new DateTime(2050, 1, 1)
            ? to.Date.AddDays(1)
            : new DateTime(2050, 1, 1);
        return copy;
    }

    private static bool ValidEditor(IndividualCardForSave card)
    {
        if (card.WhatDo == SaveAction.РедактироватьЛицо) return PersonCardSaveData.Valid(card);
        if (card.От is { } from && (from.Date < MinDate || from.Date >= MaxDate) ||
            card.До is { } to && (to.Date < MinDate || to.Date >= MaxDate)) return false;
        var editorFrom = card.От?.Date ?? MinDate;
        var editorTo = card.До?.Date ?? MaxDate.AddDays(-1);
        return editorFrom <= editorTo && PersonCardSaveData.Valid(ForSave(card));
    }

    private static bool HasOnlyLatin(string? value) => string.IsNullOrWhiteSpace(value) || value.All(char.IsAscii);

    private static bool NeedsTranslation(string? source, string? translation) =>
        !string.IsNullOrWhiteSpace(source) && !source.All(char.IsAscii) && string.IsNullOrWhiteSpace(translation);
}
