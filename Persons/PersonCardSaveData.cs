using System.Data;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.MedicalTests;
using Dapper;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Вызывает типизированные InsUpd, читает RETURN NewID и не скрывает SaveIssue.</summary>
public static class PersonCardSaveData
{
    private static readonly HashSet<string> PersonFields = new(StringComparer.Ordinal)
    {
        "КодЛица", "КодБизнесПроекта", "Проверено", "Кличка", "КодТерритории", "ИНН", "ОГРН", "ОКПО",
        "ДатаРождения", "Примечание", "ГосОрганизация", "БИК", "КорСчет", "БИКРКЦ", "SWIFT"
    };

    static PersonCardSaveData() => DapperColumnMapper.RegisterColumnMap<PersonSaveIssue>();

    /// <summary>Сохраняет физлицо с серверной политикой Check и свежей личностью.</summary>
    public static Task<PersonSaveOperationResult> SaveAsync(DbManager persons, DbManager users,
        string? windowsPrincipal, IndividualCardForSave request, PersonSaveConfirmation? confirmation = null,
        bool requisitesOperation = false, CancellationToken cancellationToken = default) =>
        RunAsync(persons, users, windowsPrincipal, request, confirmation, requisitesOperation, cancellationToken,
            allowHistoricalWrites: PersonHistoricalWriteGate.IsAllowed(persons));

    /// <summary>Сохраняет юрлицо с серверной политикой Check и свежей личностью.</summary>
    public static Task<PersonSaveOperationResult> SaveAsync(DbManager persons, DbManager users,
        string? windowsPrincipal, JuridicalCardForSave request, PersonSaveConfirmation? confirmation = null,
        bool requisitesOperation = false, CancellationToken cancellationToken = default) =>
        RunAsync(persons, users, windowsPrincipal, request, confirmation, requisitesOperation, cancellationToken,
            allowHistoricalWrites: PersonHistoricalWriteGate.IsAllowed(persons));

    internal static Task<PersonSaveOperationResult> SaveIsolatedAsync(DbManager persons, DbManager users,
        string? windowsPrincipal, IndividualCardForSave request, PersonSaveConfirmation? confirmation = null,
        bool requisitesOperation = false, CancellationToken cancellationToken = default,
        bool allowHistoricalWrites = false) =>
        RunAsync(persons, users, windowsPrincipal, request, confirmation, requisitesOperation, cancellationToken,
            allowHistoricalWrites: allowHistoricalWrites && PersonHistoricalWriteGate.IsAllowed(persons));

    internal static Task<PersonSaveOperationResult> SaveIsolatedAsync(DbManager persons, DbManager users,
        string? windowsPrincipal, JuridicalCardForSave request, PersonSaveConfirmation? confirmation = null,
        bool requisitesOperation = false, CancellationToken cancellationToken = default,
        bool allowHistoricalWrites = false) =>
        RunAsync(persons, users, windowsPrincipal, request, confirmation, requisitesOperation, cancellationToken,
            allowHistoricalWrites: allowHistoricalWrites && PersonHistoricalWriteGate.IsAllowed(persons));

    internal static async Task<PersonSaveOperationResult> RunAsync(DbManager persons, DbManager users,
        string? windowsPrincipal, PersonCardForSave request, PersonSaveConfirmation? confirmation,
        bool requisitesOperation, CancellationToken cancellationToken, int minimumAccessLevel = 2,
        bool? expectedVerified = null, bool allowHistoricalWrites = false)
    {
        if (!allowHistoricalWrites && request is IndividualCardForSave &&
            request.WhatDo is SaveAction.СоздатьКарточку or SaveAction.РедактироватьКарточку) return Denied();
        if (!Valid(request)) return Denied();
        var employee = await Employee.GetCurrentWithRolesAsync(users, windowsPrincipal, cancellationToken);
        if (employee is not { Id: > 0 }) return Denied();
        return await persons.RunDbAsync<PersonSaveOperationResult>(SQLQueries.BATCH_PersonCardSave, request,
            async connection =>
            {
                using var transaction = connection.BeginTransaction();
                var rollbackAttempted = false;
                try
                {
                    var result = await SaveInTransactionAsync(connection, transaction, request, employee,
                        confirmation, requisitesOperation, cancellationToken, minimumAccessLevel, expectedVerified,
                        allowHistoricalWrites);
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
                    }
                    else
                    {
                        try
                        {
                            if (!rollbackAttempted)
                            {
                                rollbackAttempted = true;
                                transaction.Rollback();
                            }
                        }
                        catch (Exception rollbackError)
                        {
                            throw new PersonSaveUnknownOutcomeException(result.Stage,
                                new InvalidOperationException($"Операция отклонена: {result.Status}."), rollbackError);
                        }
                    }
                    return result;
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

    internal static async Task<PersonSaveOperationResult> SaveInTransactionAsync(
        System.Data.Common.DbConnection connection, System.Data.Common.DbTransaction transaction,
        PersonCardForSave request, Employee currentUser, PersonSaveConfirmation? confirmation,
        bool requisitesOperation, CancellationToken cancellationToken, int minimumAccessLevel = 2,
        bool? expectedVerified = null, bool allowHistoricalWrites = false, bool refreshPersonFields = false, string? context = null)
    {
        if (!allowHistoricalWrites && request is IndividualCardForSave &&
            request.WhatDo is SaveAction.СоздатьКарточку or SaveAction.РедактироватьКарточку) return Denied();
        if (!Valid(request)) return Denied();
        AccessRow? access = null;
        var writeGranted = request.WhatDo == SaveAction.СоздатьЛицо
            ? CanCreate(request, currentUser)
            : (access = await HasWriteAccessAsync(connection, transaction, request, currentUser, cancellationToken, minimumAccessLevel, expectedVerified)) is not null;
        if (!writeGranted || confirmation is not null && !ValidConfirmation(confirmation, request, currentUser, writeGranted))
            return Denied();
        if (request is JuridicalCardForSave { OriginalBank: { } bank } && access is not null &&
            bank != new JuridicalCardForSave.BankSnapshot(access.Bik, access.Swift, access.CorrespondentAccount, access.RkcBik))
            return new(PersonSaveStatus.Conflict, 0, [], "Bank");
        if (refreshPersonFields && request.WhatDo == SaveAction.РедактироватьЛицо && access is not null)
        {
            request.Кличка = access.Nickname;
            request.КодТерритории = access.TerritoryId;
            request.ИНН = access.Inn;
            request.ОГРН = access.Ogrn;
            request.ОКПО = access.Okpo;
            if (request is IndividualCardForSave individual)
                individual.ДатаРождения = access.Birthday;
            request.Примечание = access.Comment;
            request.Проверено = access.Verified;
            request.КодБизнесПроекта = access.BusinessProjectId;
        }
        string Bind(IReadOnlyList<PersonSaveIssue> rows) => PersonDuplicatePolicy.Snapshot([
            currentUser.Id.ToString(), request.GetType().Name, requisitesOperation.ToString(), context,
            System.Text.Json.JsonSerializer.Serialize(request, request.GetType()),
            System.Text.Json.JsonSerializer.Serialize(rows)]);
        if (confirmation is not null)
        {
            var key = Bind(confirmation.Issues);
            if (confirmation.Issues.Count == 0 || confirmation.Issues.Any(x => x.CommandSnapshot != key))
                return Denied();
        }
        var check = PersonCardSavePolicy.Check(request, currentUser, writeGranted, confirmation, requisitesOperation);
        var parameters = Parameters(request, check);
        var procedure = request is IndividualCardForSave
            ? SQLQueries.SP_PersonIndividualCardSave : SQLQueries.SP_PersonJuridicalCardSave;
        var issues = (await connection.QueryAsync<PersonSaveIssue>(new CommandDefinition(procedure, parameters,
            transaction, commandType: CommandType.StoredProcedure, cancellationToken: cancellationToken))).ToArray();
        var newId = parameters.Get<int>("NewID");
        if (issues.Length > 0)
        {
            var key = Bind(issues);
            foreach (var issue in issues)
            {
                issue.ContextSnapshot = context;
                issue.CommandSnapshot = key;
                issue.Action = request.WhatDo;
            }
            return new(PersonSaveStatus.Issues, 0, issues, "Card");
        }
        if (newId <= 0 || request.WhatDo != SaveAction.СоздатьЛицо && newId != request.КодЛица)
            return new(PersonSaveStatus.InvalidResult, 0, [], "Card");
        return new(PersonSaveStatus.Saved, newId, [], "Card");
    }

    internal static bool Valid(PersonCardForSave request)
    {
        if (!Enum.IsDefined(request.WhatDo) || string.IsNullOrWhiteSpace(request.Кличка)) return false;
        return request.WhatDo switch
        {
            SaveAction.СоздатьЛицо => request.КодЛица == 0 && request.КодКарточки == 0 && ValidPeriod(request),
            SaveAction.СоздатьКарточку => request.КодЛица > 0 && request.КодКарточки == 0 && ValidPeriod(request),
            SaveAction.РедактироватьЛицо => request.КодЛица > 0,
            SaveAction.РедактироватьКарточку => request.КодЛица > 0 && request.КодКарточки > 0 && ValidPeriod(request),
            _ => false
        };
    }

    private static bool ValidPeriod(PersonCardForSave request) =>
        request.От.HasValue && request.До.HasValue && request.От.Value.Date < request.До.Value.Date;

    private static bool ValidConfirmation(PersonSaveConfirmation confirmation, PersonCardForSave request,
        Employee currentUser, bool writeGranted) =>
        confirmation.TargetPersonId == request.КодЛица &&
        PersonDuplicatePolicy.SameSnapshot(confirmation.ExpectedSnapshot, confirmation.ActualSnapshot) &&
        PersonDuplicatePolicy.CanContinue(confirmation.Issues, writeGranted, currentUser, request.КодЛица);

    private static bool CanCreate(PersonCardForSave request, Employee currentUser) =>
        !request.Проверено && (!request.КодБизнесПроекта.HasValue || PersonAccessPolicy.CanSelectBusinessProject(currentUser));

    private static async Task<AccessRow?> HasWriteAccessAsync(System.Data.Common.DbConnection connection,
        System.Data.Common.DbTransaction transaction, PersonCardForSave request, Employee currentUser,
        CancellationToken cancellationToken, int minimumAccessLevel, bool? expectedVerified)
    {
        var access = (await connection.QueryAsync<AccessRow>(new CommandDefinition(SQLQueries.SELECT_PersonCardAccessSnapshot,
            new { PersonId = request.КодЛица, CardId = request.КодКарточки }, transaction,
            cancellationToken: cancellationToken))).SingleOrDefault();
        if (access is null || access.AccessLevel < minimumAccessLevel) return null;
        if (expectedVerified.HasValue && access.Verified != expectedVerified.Value) return null;
        var expectedType = request is IndividualCardForSave ? 2 : 1;
        if (access.PersonType != expectedType || !expectedVerified.HasValue && request.Проверено != access.Verified) return null;
        return request.КодБизнесПроекта == access.BusinessProjectId || PersonAccessPolicy.CanSelectBusinessProject(currentUser)
            ? access : null;
    }

    private static DynamicParameters Parameters(PersonCardForSave request, bool check)
    {
        var parameters = new DynamicParameters();
        parameters.Add("WhatDo", (byte)request.WhatDo);
        parameters.Add("Check", check);
        foreach (var property in request.GetType().GetProperties())
        {
            if (property.Name == "WhatDo" || request.WhatDo == SaveAction.РедактироватьЛицо &&
                !PersonFields.Contains(property.Name)) continue;
            parameters.Add(property.Name, property.GetValue(request));
        }
        parameters.Add("NewID", dbType: DbType.Int32, direction: ParameterDirection.ReturnValue);
        return parameters;
    }

    private static PersonSaveOperationResult Denied() => new(PersonSaveStatus.Denied, 0, [], "Card");

    private sealed class AccessRow
    {
        public int AccessLevel { get; set; }
        public int PersonType { get; set; }
        public int? BusinessProjectId { get; set; }
        public bool Verified { get; set; }
        public string? Nickname { get; set; }
        public int? TerritoryId { get; set; }
        public string? Inn { get; set; }
        public string? Ogrn { get; set; }
        public string? Okpo { get; set; }
        public DateTime? Birthday { get; set; }
        public string? Comment { get; set; }
        public string? Bik { get; set; }
        public string? Swift { get; set; }
        public string? CorrespondentAccount { get; set; }
        public string? RkcBik { get; set; }
    }
}
