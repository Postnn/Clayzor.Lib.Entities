using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Составная команда: одна карточка, опциональные назначения и работодатель нового физлица.</summary>
public sealed record PersonCompositeSaveRequest(PersonCardForSave Card)
{
    /// <summary>Подтверждение совпадений с привязкой к снимку.</summary>
    public PersonSaveConfirmation? Confirmation { get; init; }
    /// <summary>Отдельная ветка Requisites для Check новой версии.</summary>
    public bool RequisitesOperation { get; init; }
    /// <summary>Перед созданием/изменением версии Natural выполнить действие 2.</summary>
    public bool UpdatePersonFirst { get; init; }
    /// <summary>Разность типов; коды лица и сотрудника назначаются сервером.</summary>
    public PersonTypeWriteRequest? Types { get; init; }
    /// <summary>Разность ответственных; коды лица и сотрудника назначаются сервером.</summary>
    public ResponsibleMergeRequest? ResponsibleEmployees { get; init; }
    /// <summary>Работодатель нового физлица; связь создаётся через контракт P32.</summary>
    public int? EmployerId { get; init; }
}

/// <summary>Координирует только составную запись в одной транзакции DS_person.</summary>
public static class PersonCompositeSaveData
{
    /// <summary>Выполняет один цикл без автоматического повтора и без SELECT для доказательства исхода.</summary>
    public static Task<PersonSaveOperationResult> SaveAsync(DbManager persons, DbManager users,
        string? windowsPrincipal, PersonCompositeSaveRequest request, CancellationToken cancellationToken = default) =>
        SaveCoreAsync(persons, users, windowsPrincipal, request, cancellationToken,
            PersonHistoricalWriteGate.IsAllowed(persons));

    internal static Task<PersonSaveOperationResult> SaveIsolatedAsync(DbManager persons, DbManager users,
        string? windowsPrincipal, PersonCompositeSaveRequest request, CancellationToken cancellationToken = default,
        bool allowHistoricalWrites = false) =>
        SaveCoreAsync(persons, users, windowsPrincipal, request, cancellationToken,
            allowHistoricalWrites && PersonHistoricalWriteGate.IsAllowed(persons));

    private static async Task<PersonSaveOperationResult> SaveCoreAsync(DbManager persons, DbManager users,
        string? windowsPrincipal, PersonCompositeSaveRequest request, CancellationToken cancellationToken,
        bool allowHistoricalWrites)
    {
        if (!allowHistoricalWrites && request.Card is IndividualCardForSave &&
            (request.UpdatePersonFirst || request.Card.WhatDo is SaveAction.СоздатьКарточку or SaveAction.РедактироватьКарточку))
            return new(PersonSaveStatus.Denied, 0, [], "Card");
        if (!ValidRequest(request)) return new(PersonSaveStatus.Denied, 0, [], "Card");
        var currentUser = await Employee.GetCurrentWithRolesAsync(users, windowsPrincipal, cancellationToken);
        if (currentUser is not { Id: > 0 }) return new(PersonSaveStatus.Denied, 0, [], "Card");
        if (request.Card.WhatDo == SaveAction.СоздатьЛицо && request.ResponsibleEmployees is { } assignment)
        {
            var ids = assignment.DesiredIds?.ToArray();
            if (assignment.ExpectedIds is not { Count: 0 } || ids is not { Length: > 0 } ||
                ids.Any(id => id <= 0) || ids.Distinct().Count() != ids.Length ||
                !PersonAccessPolicy.CanAssignOnCreate(currentUser) && (ids.Length != 1 || ids[0] != currentUser.Id))
                return new(PersonSaveStatus.Denied, 0, [], "ResponsibleEmployees");
            request = request with { ResponsibleEmployees = assignment with { ExpectedIds = [], DesiredIds = ids } };
        }
        return await persons.RunDbAsync<PersonSaveOperationResult>(SQLQueries.BATCH_PersonCardSave, request,
            async connection =>
            {
                using var transaction = connection.BeginTransaction();
                var rollbackAttempted = false;
                try
                {
                    var personId = request.Card.КодЛица;
                    var context = PersonDuplicatePolicy.Snapshot([System.Text.Json.JsonSerializer.Serialize(new
                    {
                        request.UpdatePersonFirst, request.EmployerId, request.ResponsibleEmployees, request.Types,
                        Card = (object)request.Card, request.RequisitesOperation, Actor = currentUser.Id
                    })]);
                    if (request.Confirmation is { } consent && (consent.Issues.Count == 0 ||
                        consent.Issues.Any(x => x.ContextSnapshot != context ||
                            x.Action != request.Card.WhatDo && !(request.UpdatePersonFirst && x.Action == SaveAction.РедактироватьЛицо))))
                        return Rollback(transaction, Failure(false, "Card"), ref rollbackAttempted);
                    PersonSaveConfirmation? For(SaveAction action) =>
                        request.Confirmation?.Issues.FirstOrDefault()?.Action == action ? request.Confirmation : null;
                    if (request.UpdatePersonFirst)
                    {
                        var person = await PersonCardSaveData.SaveInTransactionAsync(connection, transaction,
                            request.Card.WithAction(SaveAction.РедактироватьЛицо), currentUser,
                            For(SaveAction.РедактироватьЛицо), false, cancellationToken, allowHistoricalWrites: allowHistoricalWrites,
                            refreshPersonFields: true, context: context);
                        if (person.Status != PersonSaveStatus.Saved) return Rollback(transaction, person, ref rollbackAttempted);
                    }
                    var card = await PersonCardSaveData.SaveInTransactionAsync(connection, transaction,
                        request.Card, currentUser, For(request.Card.WhatDo), request.RequisitesOperation, cancellationToken,
                        allowHistoricalWrites: allowHistoricalWrites, context: context);
                    if (card.Status != PersonSaveStatus.Saved) return Rollback(transaction, card, ref rollbackAttempted);
                    personId = card.NewId;

                    if (request.Types is not null)
                    {
                        var types = request.Types with { PersonId = personId, CurrentEmployeeId = currentUser.Id };
                        var result = await PersonTypeWriteData.SaveInTransactionAsync(connection, transaction,
                            types, cancellationToken);
                        if (result is not (PersonTypeSaveStatus.Saved or PersonTypeSaveStatus.NoChanges))
                            return Rollback(transaction, Failure(result == PersonTypeSaveStatus.Conflict, "Types"), ref rollbackAttempted);
                    }
                    if (request.ResponsibleEmployees is not null)
                    {
                        var responsible = request.ResponsibleEmployees with { PersonId = personId, CurrentEmployeeId = currentUser.Id };
                        var result = await ResponsibleEmployeeWriteData.MergeInTransactionAsync(connection,
                            transaction, responsible, cancellationToken);
                        if (result is not (ResponsibleWriteStatus.Saved or ResponsibleWriteStatus.NoChanges))
                            return Rollback(transaction, Failure(result == ResponsibleWriteStatus.Conflict, "ResponsibleEmployees"), ref rollbackAttempted);
                    }
                    if (request.EmployerId is int employerId)
                    {
                        var link = new PersonLinkWriteRequest(0, ТипыСвязейЛиц.Место_работы_Работник,
                            employerId, personId, null, null, "", 0, employerId, true, null);
                        var result = await PersonLinkData.SaveInTransactionAsync(connection, transaction, link, cancellationToken);
                        if (result.Status is not (PersonLinkWriteStatus.Saved or PersonLinkWriteStatus.NoChanges))
                            return Rollback(transaction, Failure(result.Status == PersonLinkWriteStatus.Conflict, "EmployerLink"), ref rollbackAttempted);
                    }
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
                    return new(PersonSaveStatus.Saved, personId, [], "Complete");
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

    private static bool ValidRequest(PersonCompositeSaveRequest request)
    {
        if (request.Card is not (IndividualCardForSave or JuridicalCardForSave) ||
            request.UpdatePersonFirst && request.Card.WhatDo is not (SaveAction.СоздатьКарточку or SaveAction.РедактироватьКарточку) ||
            request.EmployerId is <= 0 || request.EmployerId.HasValue && request.Card is not IndividualCardForSave) return false;
        return request.Card.WhatDo == SaveAction.СоздатьЛицо ||
            request.Types is null && request.ResponsibleEmployees is null && request.EmployerId is null;
    }

    private static PersonSaveOperationResult Failure(bool conflict, string stage) =>
        new(conflict ? PersonSaveStatus.Conflict : PersonSaveStatus.Denied, 0, [], stage);

    private static PersonSaveOperationResult Rollback(System.Data.Common.DbTransaction transaction,
        PersonSaveOperationResult result, ref bool rollbackAttempted)
    {
        if (!rollbackAttempted)
        {
            try
            {
                rollbackAttempted = true;
                transaction.Rollback();
            }
            catch (Exception rollbackError)
            {
                throw new PersonSaveUnknownOutcomeException(result.Stage,
                    new InvalidOperationException($"Операция отклонена: {result.Status}."), rollbackError);
            }
        }
        return result with { NewId = 0 };
    }
}
