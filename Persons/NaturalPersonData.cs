using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Dapper;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Согласованный снимок Natural с исходными назначениями и сведениями об изменении.</summary>
public sealed record NaturalPersonReadResult(IndividualCardForSave Card, bool EditCard,
    IReadOnlyList<int> ResponsibleIds, IReadOnlyList<int> TypeIds, int? ChangedBy, DateTime? ChangedAt, int AccessLevel)
{
    /// <summary>Создание нового лица.</summary>
    public bool Creating => Card.КодЛица == 0;

    /// <summary>Число версий выбранного лица при чтении существующей карточки.</summary>
    public int CardCount { get; init; }
}

/// <summary>Читает Natural по id карточки либо personID/idClient и проверяет псевдоним.</summary>
public static class NaturalPersonData
{
    private static readonly DateTime MinDate = new(1980, 1, 1);
    private static readonly DateTime MaxDate = new(2050, 1, 1);

    /// <summary>Загружает новую запись, существующее лицо или выбранную версию без записи.</summary>
    public static async Task<NaturalPersonReadResult?> ReadAsync(DbManager db, int cardId, int? personId,
        bool editCard, CancellationToken cancellationToken = default)
    {
        if (cardId > 0)
        {
            var card = (await db.QueryRequiredAsync<CardRow>(SQLQueries.SELECT_NaturalCard,
                new { CardId = cardId }, cancellationToken)).SingleOrDefault();
            if (card is null || personId.HasValue && card.PersonId != personId.Value) return null;
            var person = await ReadPersonAsync(db, card.PersonId, cancellationToken);
            if (person is null) return null;
            person.Card.WhatDo = SaveAction.РедактироватьКарточку;
            person.Card.КодКарточки = card.CardId;
            person.Card.От = card.StorageFrom == MinDate ? null : card.StorageFrom.Date;
            person.Card.До = card.StorageTo == MaxDate ? null : card.StorageTo.Date.AddDays(-1);
            person.Card.КодОргПравФормы = card.IncorporationFormId;
            person.Card.ФамилияРус = card.LastNameRus;
            person.Card.ИмяРус = card.FirstNameRus;
            person.Card.ОтчествоРус = card.MiddleNameRus;
            person.Card.ФамилияЛат = card.LastNameLat;
            person.Card.ИмяЛат = card.FirstNameLat;
            person.Card.ОтчествоЛат = card.MiddleNameLat;
            person.Card.Пол = card.Sex;
            person.Card.ОКОНХ = card.Okonh;
            person.Card.ОКВЭД = card.Okved;
            person.Card.КПП = card.Kpp;
            person.Card.КодЖД = card.RwId;
            person.Card.АдресЮридический = card.AddressLegal;
            person.Card.АдресЮридическийЛат = card.AddressLegalLat;
            return person with { EditCard = true, CardCount = card.CardCount };
        }
        if (personId is > 0)
        {
            var result = await ReadPersonAsync(db, personId.Value, cancellationToken);
            if (result is null) return null;
            if (editCard)
            {
                result.Card.WhatDo = SaveAction.СоздатьКарточку;
                result.Card.От = MinDate;
                result.Card.До = MaxDate;
            }
            return result with { EditCard = editCard };
        }
        if (cardId != 0 || personId.HasValue) return null;
        return new(new IndividualCardForSave { WhatDo = SaveAction.СоздатьЛицо }, false, [], [], null, null, 0);
    }

    /// <summary>Удаляет версию одной атомарной командой; нулевое число строк означает отказ или конкурентное изменение.</summary>
    public static Task<PersonSaveOperationResult> DeleteAsync(DbManager persons, DbManager users,
        string? windowsPrincipal, int cardId, int personId, CancellationToken cancellationToken = default) =>
        DeleteCoreAsync(persons, users, windowsPrincipal, cardId, personId, cancellationToken,
            PersonHistoricalWriteGate.IsAllowed(persons));

    internal static Task<PersonSaveOperationResult> DeleteIsolatedAsync(DbManager persons, DbManager users,
        string? windowsPrincipal, int cardId, int personId, CancellationToken cancellationToken = default,
        bool allowHistoricalWrites = false) =>
        DeleteCoreAsync(persons, users, windowsPrincipal, cardId, personId, cancellationToken,
            allowHistoricalWrites && PersonHistoricalWriteGate.IsAllowed(persons));

    private static async Task<PersonSaveOperationResult> DeleteCoreAsync(DbManager persons, DbManager users,
        string? windowsPrincipal, int cardId, int personId, CancellationToken cancellationToken,
        bool allowHistoricalWrites)
    {
        if (!allowHistoricalWrites || cardId <= 0 || personId <= 0) return new(PersonSaveStatus.Denied, 0, [], "Card");
        var currentUser = await Employee.GetCurrentWithRolesAsync(users, windowsPrincipal, cancellationToken);
        if (currentUser is not { Id: > 0 }) return new(PersonSaveStatus.Denied, 0, [], "Card");
        cancellationToken.ThrowIfCancellationRequested();
        var affected = await persons.RunDbAsync(SQLQueries.BATCH_NaturalCardDelete, new { cardId, personId },
            connection => connection.ExecuteAsync(new CommandDefinition(SQLQueries.DELETE_NaturalCard,
                new { CardId = cardId, PersonId = personId }, cancellationToken: cancellationToken)));
        return affected == 1
            ? new(PersonSaveStatus.Saved, personId, [], "Deleted")
            : new(PersonSaveStatus.Conflict, 0, [], "Card");
    }

    /// <summary>Проверяет другого владельца псевдонима без исключения пустого значения в запрос.</summary>
    public static async Task<bool> NicknameExistsAsync(DbManager db, string? nickname, int personId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(nickname)) return false;
        return (await db.QueryRequiredAsync<int>(SQLQueries.EXISTS_NaturalNickname,
            new { Nickname = nickname, PersonId = personId }, cancellationToken)).Any();
    }

    private static async Task<NaturalPersonReadResult?> ReadPersonAsync(DbManager db, int personId,
        CancellationToken cancellationToken)
    {
        var row = (await db.QueryRequiredAsync<PersonRow>(SQLQueries.SELECT_NaturalPerson,
            new { PersonId = personId }, cancellationToken)).SingleOrDefault();
        if (row is null) return null;
        var form = (await db.QueryRequiredAsync<int?>(SQLQueries.SELECT_NaturalCurrentForm,
            new { PersonId = personId }, cancellationToken)).FirstOrDefault();
        var responsible = (await db.QueryRequiredAsync<int>(SQLQueries.SELECT_NaturalResponsibleIds,
            new { PersonId = personId }, cancellationToken)).ToArray();
        var types = (await db.QueryRequiredAsync<int>(SQLQueries.SELECT_NaturalTypeIds,
            new { PersonId = personId }, cancellationToken)).ToArray();
        return new(new IndividualCardForSave
        {
            WhatDo = SaveAction.РедактироватьЛицо, КодЛица = row.PersonId, Кличка = row.Nickname,
            КодБизнесПроекта = row.BusinessProjectId, КодТерритории = row.TerritoryId, ИНН = row.Inn,
            ОГРН = row.Ogrn, ОКПО = row.Okpo, ДатаРождения = row.Birthday, Примечание = row.Comment,
            Проверено = row.Verified, КодОргПравФормы = form
        }, false, responsible, types, row.ChangedBy, row.ChangedAt, row.AccessLevel);
    }

    private sealed class PersonRow
    {
        public int PersonId { get; set; }
        public string? Nickname { get; set; }
        public int? BusinessProjectId { get; set; }
        public int? TerritoryId { get; set; }
        public string? Inn { get; set; }
        public string? Ogrn { get; set; }
        public string? Okpo { get; set; }
        public DateTime? Birthday { get; set; }
        public string? Comment { get; set; }
        public bool Verified { get; set; }
        public int AccessLevel { get; set; }
        public int? ChangedBy { get; set; }
        public DateTime? ChangedAt { get; set; }
    }

    private sealed class CardRow
    {
        public int CardId { get; set; }
        public int PersonId { get; set; }
        public DateTime StorageFrom { get; set; }
        public DateTime StorageTo { get; set; }
        public int? IncorporationFormId { get; set; }
        public string? LastNameRus { get; set; }
        public string? FirstNameRus { get; set; }
        public string? MiddleNameRus { get; set; }
        public string? LastNameLat { get; set; }
        public string? FirstNameLat { get; set; }
        public string? MiddleNameLat { get; set; }
        public char? Sex { get; set; }
        public string? Okonh { get; set; }
        public string? Okved { get; set; }
        public string? Kpp { get; set; }
        public string? RwId { get; set; }
        public string? AddressLegal { get; set; }
        public string? AddressLegalLat { get; set; }
        public int CardCount { get; set; }
    }
}
