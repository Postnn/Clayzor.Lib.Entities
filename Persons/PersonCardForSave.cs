using Clayzor.Lib.Entities.Inventory;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Действия штатных процедур InsUpd карточек лиц.</summary>
public enum SaveAction : byte
{
    /// <summary>Создать лицо и начальную карточку.</summary>
    СоздатьЛицо = 0,
    /// <summary>Создать новую версию карточки существующего лица.</summary>
    СоздатьКарточку = 1,
    /// <summary>Изменить только поля лица.</summary>
    РедактироватьЛицо = 2,
    /// <summary>Изменить существующую версию карточки.</summary>
    РедактироватьКарточку = 3
}

/// <summary>Общие параметры InsUpd; null сохраняется как NULL и не заменяется пустой строкой.</summary>
public abstract class PersonCardForSave
{
    /// <summary>Действие 0–3.</summary>
    public SaveAction WhatDo { get; set; }
    /// <summary>Код существующего лица либо 0 при создании.</summary>
    public int КодЛица { get; set; }
    /// <summary>Код версии карточки либо 0.</summary>
    public int КодКарточки { get; set; }
    /// <summary>Бизнес-проект.</summary>
    public int? КодБизнесПроекта { get; set; }
    /// <summary>Серверный признак проверенности, а не клиентское подтверждение.</summary>
    public bool Проверено { get; set; }
    /// <summary>Псевдоним лица.</summary>
    public string? Кличка { get; set; }
    /// <summary>Территория регистрации.</summary>
    public int? КодТерритории { get; set; }
    /// <summary>ИНН с сохранением ведущих нулей.</summary>
    public string? ИНН { get; set; }
    /// <summary>ОГРН.</summary>
    public string? ОГРН { get; set; }
    /// <summary>ОКПО.</summary>
    public string? ОКПО { get; set; }
    /// <summary>Примечание.</summary>
    public string? Примечание { get; set; }
    /// <summary>Включительное начало версии.</summary>
    public DateTime? От { get; set; }
    /// <summary>Исключительное окончание версии.</summary>
    public DateTime? До { get; set; }
    /// <summary>Организационно-правовая форма.</summary>
    public int? КодОргПравФормы { get; set; }
    /// <summary>ОКОНХ.</summary>
    public string? ОКОНХ { get; set; }
    /// <summary>ОКВЭД.</summary>
    public string? ОКВЭД { get; set; }
    /// <summary>КПП.</summary>
    public string? КПП { get; set; }
    /// <summary>Код железной дороги.</summary>
    public string? КодЖД { get; set; }
    /// <summary>Юридический адрес.</summary>
    public string? АдресЮридический { get; set; }
    /// <summary>Юридический адрес в латинице.</summary>
    public string? АдресЮридическийЛат { get; set; }

    internal PersonCardForSave WithAction(SaveAction action)
    {
        var copy = (PersonCardForSave)MemberwiseClone();
        copy.WhatDo = action;
        return copy;
    }
}

/// <summary>Параметры `sp_Лица_InsUpd_КарточкиФизЛиц`.</summary>
public sealed class IndividualCardForSave : PersonCardForSave
{
    /// <summary>Дата рождения без смещения часового пояса.</summary>
    public DateTime? ДатаРождения { get; set; }
    /// <summary>Фамилия на русском.</summary>
    public string? ФамилияРус { get; set; }
    /// <summary>Имя на русском.</summary>
    public string? ИмяРус { get; set; }
    /// <summary>Отчество на русском.</summary>
    public string? ОтчествоРус { get; set; }
    /// <summary>Фамилия в латинице.</summary>
    public string? ФамилияЛат { get; set; }
    /// <summary>Имя в латинице.</summary>
    public string? ИмяЛат { get; set; }
    /// <summary>Отчество в латинице.</summary>
    public string? ОтчествоЛат { get; set; }
    /// <summary>Пол одним символом.</summary>
    public char? Пол { get; set; }
}

/// <summary>Параметры `sp_Лица_InsUpd_КарточкиЮрЛиц`.</summary>
public sealed class JuridicalCardForSave : PersonCardForSave
{
    // Локальный снимок редактора сохраняется при WithAction и не экспортируется в параметры InsUpd.
    internal sealed record BankSnapshot(string? Bik, string? Swift, string? Account, string? RkcBik);
    internal BankSnapshot? OriginalBank { get; init; }

    /// <summary>Признак государственной организации 0/1.</summary>
    public int ГосОрганизация { get; set; }
    /// <summary>БИК банка.</summary>
    public string? БИК { get; set; }
    /// <summary>Корреспондентский счёт.</summary>
    public string? КорСчет { get; set; }
    /// <summary>БИК РКЦ.</summary>
    public string? БИКРКЦ { get; set; }
    /// <summary>SWIFT.</summary>
    public string? SWIFT { get; set; }
    /// <summary>Краткое название на русском.</summary>
    public string? КраткоеНазваниеРус { get; set; }
    /// <summary>Краткое название на русском в родительном падеже.</summary>
    public string? КраткоеНазваниеРусРП { get; set; }
    /// <summary>Краткое название в латинице.</summary>
    public string? КраткоеНазваниеЛат { get; set; }
    /// <summary>Полное название.</summary>
    public string? ПолноеНазвание { get; set; }
}

/// <summary>Серверное доказательство подтверждения совпадений для неизменённого снимка.</summary>
public sealed record PersonSaveConfirmation(int TargetPersonId, string ExpectedSnapshot, string ActualSnapshot,
    IReadOnlyList<PersonSaveIssue> Issues);

/// <summary>Исход одной или составной операции сохранения.</summary>
public enum PersonSaveStatus
{
    /// <summary>Операция подтверждена.</summary>
    Saved,
    /// <summary>Процедура вернула совпадения без SQL-исключения.</summary>
    Issues,
    /// <summary>Вход, личность или права не подтверждены.</summary>
    Denied,
    /// <summary>Исходный набор изменился либо зависимая операция конфликтует.</summary>
    Conflict,
    /// <summary>Процедура не вернула допустимый код лица.</summary>
    InvalidResult
}

/// <summary>Результат с кодом лица, совпадениями и этапом, на котором операция остановлена.</summary>
public sealed record PersonSaveOperationResult(PersonSaveStatus Status, int NewId,
    IReadOnlyList<PersonSaveIssue> Issues, string Stage);

/// <summary>Определяет Check отдельно от Verified, клиентского Confirmed и права записи.</summary>
public static class PersonCardSavePolicy
{
    /// <summary>Действие 2 ставит Check=writeGranted; версии 1/3 ставят Check=тип операции независимо от подтверждения.</summary>
    public static bool Check(PersonCardForSave request, Employee currentUser, bool writeGranted,
        PersonSaveConfirmation? confirmation, bool requisitesOperation)
    {
        if (!writeGranted) return false;
        if (request.WhatDo == SaveAction.РедактироватьЛицо) return true;
        if (request.WhatDo is SaveAction.СоздатьКарточку or SaveAction.РедактироватьКарточку) return requisitesOperation;
        if (confirmation is not null)
            return confirmation.TargetPersonId == request.КодЛица &&
                string.Equals(confirmation.ExpectedSnapshot, confirmation.ActualSnapshot, StringComparison.Ordinal) &&
                PersonDuplicatePolicy.CanContinue(confirmation.Issues, writeGranted, currentUser, request.КодЛица);
        return false;
    }
}
