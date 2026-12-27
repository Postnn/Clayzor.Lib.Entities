using System.Data;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Dapper;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Режим удаления лица, выбранный пользователем явно.</summary>
public enum PersonDeleteMode
{
    /// <summary>Режим не выбран.</summary>
    Unspecified,
    /// <summary>Без замещающего лица.</summary>
    WithoutReplacement,
    /// <summary>С замещающим лицом.</summary>
    WithReplacement
}

/// <summary>Доступная сторона предпросмотра удаления.</summary>
public sealed record PersonDeleteParty(int PersonId, PersonAccessLevel Level, bool Verified, int PersonType, string Nickname)
{
    /// <summary>Разрешение удаления по уровню и проверенности.</summary>
    public bool CanDelete => PersonAccessPolicy.CanDeletePerson(Level, Verified);
}

/// <summary>Снимок подтверждения пользователя, сверяемый перед записью.</summary>
public sealed record PersonDeleteConfirmation(PersonDeleteMode Mode, PersonDeleteParty Source,
    PersonDeleteParty? Replacement);

/// <summary>Предпросмотр пары и предупреждение о разных видах.</summary>
public sealed record PersonDeletePreview(PersonDeleteConfirmation Confirmation)
{
    /// <summary>Нужно предупреждение о потере реквизитов разного вида.</summary>
    public bool DifferentPersonTypeWarning => Confirmation.Replacement is { } replacement &&
        replacement.PersonType != Confirmation.Source.PersonType;
}

/// <summary>Исход предпросмотра или выполнения удаления.</summary>
public enum PersonDeleteStatus
{
    /// <summary>Предпросмотр готов или удаление подтверждено.</summary>
    Ready,
    /// <summary>Некорректный источник или режим.</summary>
    Invalid,
    /// <summary>Источник не найден.</summary>
    SourceNotFound,
    /// <summary>Источник недоступен.</summary>
    SourceAccessDenied,
    /// <summary>Недостаточно прав на удаление.</summary>
    DeleteDenied,
    /// <summary>Замещение на себя.</summary>
    SelfReplacement,
    /// <summary>Замещение не найдено.</summary>
    ReplacementNotFound,
    /// <summary>Замещение недоступно.</summary>
    ReplacementAccessDenied,
    /// <summary>Режим не выбран.</summary>
    ModeRequired,
    /// <summary>Транспорт не зарегистрирован для изолированной записи.</summary>
    GateBlocked,
    /// <summary>Права, вид или стороны изменились после подтверждения.</summary>
    Conflict,
    /// <summary>Текущий сотрудник не подтверждён.</summary>
    EmployeeDenied
}

/// <summary>Результат операции без повторного вызова.</summary>
public sealed record PersonDeleteResult(PersonDeleteStatus Status, int? ReplacementPersonId = null);

/// <summary>Предпросмотр и однократное выполнение удаления после свежей проверки сторон.</summary>
public static class PersonDeleteData
{
    private const string DeleteProcedure = "master.dbo.sp_Delete_Лицо";

    /// <summary>Читает доступную сторону, включая псевдоним только после разрешения.</summary>
    public static async Task<PersonDeleteParty?> ReadPartyAsync(DbManager persons, int personId,
        CancellationToken cancellationToken = default)
    {
        if (personId <= 0) return null;
        var access = await PersonAccessData.ReadSnapshotAsync(persons, personId, cancellationToken);
        if (access is null || access.Level == PersonAccessLevel.None) return null;
        var nickname = await PersonInfoData.ReadNameAsync(persons, personId, cancellationToken);
        return nickname is null ? null : new(personId, access.Level, access.Verified, access.PersonType, nickname);
    }

    /// <summary>Формирует предпросмотр без вызова процедуры удаления.</summary>
    public static async Task<(PersonDeleteStatus Status, PersonDeletePreview? Preview)> PreviewAsync(
        DbManager persons, int sourceId, int? replacementId, PersonDeleteMode mode,
        CancellationToken cancellationToken = default)
    {
        if (sourceId <= 0 || replacementId is <= 0) return (PersonDeleteStatus.Invalid, null);
        if (mode == PersonDeleteMode.Unspecified) return (PersonDeleteStatus.ModeRequired, null);
        if (mode is not (PersonDeleteMode.WithReplacement or PersonDeleteMode.WithoutReplacement))
            return (PersonDeleteStatus.Invalid, null);
        if (replacementId == sourceId) return (PersonDeleteStatus.SelfReplacement, null);
        if (mode == PersonDeleteMode.WithReplacement && replacementId is null ||
            mode == PersonDeleteMode.WithoutReplacement && replacementId is not null)
            return (PersonDeleteStatus.Invalid, null);
        var source = await ReadPartyAsync(persons, sourceId, cancellationToken);
        if (source is null) return (PersonDeleteStatus.SourceNotFound, null);
        if (!source.CanDelete) return (PersonDeleteStatus.DeleteDenied, null);
        var replacement = replacementId.HasValue
            ? await ReadPartyAsync(persons, replacementId.Value, cancellationToken) : null;
        if (replacementId.HasValue && replacement is null) return (PersonDeleteStatus.ReplacementNotFound, null);
        return (PersonDeleteStatus.Ready,
            new PersonDeletePreview(new PersonDeleteConfirmation(mode, source, replacement)));
    }

    /// <summary>Выполняет один вызов после проверки gate, сотрудника и точного снимка подтверждения.</summary>
    public static async Task<PersonDeleteResult> ExecuteConfirmedAsync(DbManager persons, DbManager users,
        string? windowsPrincipal, PersonDeleteConfirmation? confirmation,
        CancellationToken cancellationToken = default)
    {
        if (!PersonDeleteWriteGate.IsAllowed(users)) return new(PersonDeleteStatus.GateBlocked);
        if (confirmation is null || confirmation.Mode is not (PersonDeleteMode.WithReplacement or PersonDeleteMode.WithoutReplacement) ||
            confirmation.Mode == PersonDeleteMode.WithReplacement && confirmation.Replacement is null ||
            confirmation.Mode == PersonDeleteMode.WithoutReplacement && confirmation.Replacement is not null ||
            confirmation.Replacement?.PersonId == confirmation.Source.PersonId)
            return new(PersonDeleteStatus.Invalid);
        var currentUser = await Employee.GetCurrentWithRolesAsync(users, windowsPrincipal, cancellationToken);
        if (currentUser is not { Id: > 0 }) return new(PersonDeleteStatus.EmployeeDenied);
        var source = await ReadPartyAsync(persons, confirmation.Source.PersonId, cancellationToken);
        if (source is null || !source.CanDelete || !Same(source, confirmation.Source))
            return new(PersonDeleteStatus.Conflict);
        var replacementId = confirmation.Replacement?.PersonId;
        var replacement = replacementId.HasValue
            ? await ReadPartyAsync(persons, replacementId.Value, cancellationToken) : null;
        if (replacementId.HasValue &&
            (replacement is null || !Same(replacement, confirmation.Replacement!)))
            return new(PersonDeleteStatus.Conflict);

        await users.RunDbAsync(DeleteProcedure, confirmation, connection =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return connection.ExecuteAsync(
                new CommandDefinition(DeleteProcedure,
                    new { КодЛицаУдаляемого = confirmation.Source.PersonId,
                        КодЛицаЗамещающего = replacementId ?? -1, Выполнить = 1 },
                    commandType: CommandType.StoredProcedure, cancellationToken: cancellationToken));
        });
        return new(PersonDeleteStatus.Ready, replacementId);
    }

    private static bool Same(PersonDeleteParty current, PersonDeleteParty expected) =>
        current.Level == expected.Level && current.Verified == expected.Verified && current.PersonType == expected.PersonType;
}
