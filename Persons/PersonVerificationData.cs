using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Выполняет явную установку или снятие Verified через действие 2 с серверным уровнем 4.</summary>
public static class PersonVerificationData
{
    /// <summary>Перечитывает допустимые поля, сравнивает исходный Verified и не инвертирует состояние второго окна.</summary>
    public static async Task<PersonSaveOperationResult> SaveAsync(DbManager persons, DbManager users,
        string? windowsPrincipal, int personId, int personType, bool expectedVerified, bool desiredVerified,
        CancellationToken cancellationToken = default)
    {
        if (personId <= 0 || personType is not (1 or 2) || expectedVerified == desiredVerified)
            return new(PersonSaveStatus.Denied, 0, [], "Verification");
        PersonCardForSave? card;
        int accessLevel;
        if (personType == 2)
        {
            var loaded = await NaturalPersonData.ReadAsync(persons, 0, personId, false, cancellationToken);
            card = loaded?.Card;
            accessLevel = loaded?.AccessLevel ?? 0;
        }
        else
        {
            var loaded = await JuridicalPersonData.ReadAsync(persons, 0, personId, false,
                cancellationToken: cancellationToken);
            card = loaded?.Card;
            accessLevel = loaded?.AccessLevel ?? 0;
        }
        if (card is null || accessLevel != (int)PersonAccessLevel.Administrator)
            return new(PersonSaveStatus.Denied, 0, [], "Verification");
        if (card.Проверено != expectedVerified)
            return new(PersonSaveStatus.Conflict, 0, [], "Verification");
        card.WhatDo = SaveAction.РедактироватьЛицо;
        card.Проверено = desiredVerified;
        return await PersonCardSaveData.RunAsync(persons, users, windowsPrincipal, card, null, false,
            cancellationToken, (int)PersonAccessLevel.Administrator, expectedVerified);
    }
}
