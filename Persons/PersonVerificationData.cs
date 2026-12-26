using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Dapper;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Выполняет явную установку или снятие Verified через действие 2 с серверным уровнем 4.</summary>
public static class PersonVerificationData
{
    /// <summary>Читает актуальные поля под блокировкой и применяет желаемое состояние в той же транзакции.</summary>
    public static Task<PersonSaveOperationResult> SaveAsync(DbManager persons, DbManager users,
        string? windowsPrincipal, int personId, int personType, bool expectedVerified, bool desiredVerified,
        CancellationToken cancellationToken = default) =>
        SaveAsync(persons, users, windowsPrincipal, personId, personType, expectedVerified, desiredVerified,
            cancellationToken, confirmation: null);

    /// <summary>Читает актуальные поля под блокировкой и применяет желаемое состояние с подтверждением совпадений.</summary>
    public static async Task<PersonSaveOperationResult> SaveAsync(DbManager persons, DbManager users,
        string? windowsPrincipal, int personId, int personType, bool expectedVerified, bool desiredVerified,
        CancellationToken cancellationToken, PersonSaveConfirmation? confirmation)
    {
        if (personId <= 0 || personType is not (1 or 2) || expectedVerified == desiredVerified)
            return new(PersonSaveStatus.Denied, 0, [], "Verification");
        var currentUser = await Employee.GetCurrentWithRolesAsync(users, windowsPrincipal, cancellationToken);
        if (currentUser is not { Id: > 0 }) return new(PersonSaveStatus.Denied, 0, [], "Verification");
        return await persons.RunDbAsync<PersonSaveOperationResult>(SQLQueries.BATCH_PersonCardSave, null,
            async connection =>
            {
                using var transaction = connection.BeginTransaction();
                var rollbackAttempted = false;
                try
                {
                    var row = (await connection.QueryAsync<CurrentRow>(new CommandDefinition(
                        SQLQueries.SELECT_PersonVerificationCurrent, new { PersonId = personId, PersonType = personType },
                        transaction, cancellationToken: cancellationToken))).SingleOrDefault();
                    if (row is null || row.AccessLevel != (int)PersonAccessLevel.Administrator)
                        return Rollback(transaction, new(PersonSaveStatus.Denied, 0, [], "Verification"), ref rollbackAttempted);
                    if (row.Verified != expectedVerified)
                        return Rollback(transaction, new(PersonSaveStatus.Conflict, 0, [], "Verification"), ref rollbackAttempted);
                    var card = Card(row, desiredVerified);
                    var result = await PersonCardSaveData.SaveInTransactionAsync(connection, transaction, card,
                        currentUser, confirmation, false, cancellationToken, (int)PersonAccessLevel.Administrator, row.Verified);
                    if (result.Status == PersonSaveStatus.Saved)
                    {
                        try { transaction.Commit(); }
                        catch (Exception commitError)
                        {
                            Exception? rollbackError = null;
                            if (!rollbackAttempted)
                            {
                                rollbackAttempted = true;
                                try { transaction.Rollback(); }
                                catch (Exception error) { rollbackError = error; }
                            }
                            throw new PersonSaveUnknownOutcomeException("Commit", commitError, rollbackError);
                        }
                        return result;
                    }
                    return Rollback(transaction, result, ref rollbackAttempted);
                }
                catch (Exception operationError) when (operationError is not PersonSaveUnknownOutcomeException)
                {
                    if (!rollbackAttempted)
                    {
                        rollbackAttempted = true;
                        try { transaction.Rollback(); }
                        catch (Exception rollbackError)
                        {
                            throw new PersonSaveUnknownOutcomeException("Rollback", operationError, rollbackError);
                        }
                    }
                    throw;
                }
            });
    }

    private static PersonCardForSave Card(CurrentRow row, bool desired)
    {
        PersonCardForSave card = row.PersonType == 2
            ? new IndividualCardForSave { ДатаРождения = row.Birthday }
            : new JuridicalCardForSave
            {
                ГосОрганизация = row.IsStateOrganization ? 1 : 0, БИК = row.Bik,
                КорСчет = row.CorrespondentAccount, БИКРКЦ = row.RkcBik, SWIFT = row.Swift
            };
        card.WhatDo = SaveAction.РедактироватьЛицо;
        card.КодЛица = row.PersonId;
        card.Кличка = row.Nickname;
        card.КодБизнесПроекта = row.BusinessProjectId;
        card.КодТерритории = row.TerritoryId;
        card.ИНН = row.Inn;
        card.ОГРН = row.Ogrn;
        card.ОКПО = row.Okpo;
        card.Примечание = row.Comment;
        card.Проверено = desired;
        return card;
    }

    private static PersonSaveOperationResult Rollback(System.Data.Common.DbTransaction transaction,
        PersonSaveOperationResult result, ref bool rollbackAttempted)
    {
        if (!rollbackAttempted)
        {
            try { rollbackAttempted = true; transaction.Rollback(); }
            catch (Exception rollbackError)
            {
                throw new PersonSaveUnknownOutcomeException(result.Stage,
                    new InvalidOperationException($"Операция отклонена: {result.Status}."), rollbackError);
            }
        }
        return result;
    }

    private sealed class CurrentRow
    {
        public int PersonId { get; set; }
        public int PersonType { get; set; }
        public int AccessLevel { get; set; }
        public string? Nickname { get; set; }
        public int? BusinessProjectId { get; set; }
        public int? TerritoryId { get; set; }
        public bool Verified { get; set; }
        public string? Inn { get; set; }
        public string? Ogrn { get; set; }
        public string? Okpo { get; set; }
        public DateTime? Birthday { get; set; }
        public string? Comment { get; set; }
        public bool IsStateOrganization { get; set; }
        public string? Bik { get; set; }
        public string? CorrespondentAccount { get; set; }
        public string? RkcBik { get; set; }
        public string? Swift { get; set; }
    }
}
