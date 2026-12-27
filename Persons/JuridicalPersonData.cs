using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Dapper;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Согласованный снимок ЮЛ, выбранной версии и исходных назначений.</summary>
public sealed record JuridicalPersonReadResult(JuridicalCardForSave Card, bool EditCard,
    IReadOnlyList<int> ResponsibleIds, IReadOnlyList<int> TypeIds, int? ChangedBy, DateTime? ChangedAt, int AccessLevel)
{
    /// <summary>Создание нового лица.</summary>
    public bool Creating => Card.КодЛица == 0;
    /// <summary>Число версий выбранного лица.</summary>
    public int CardCount { get; init; }
}

/// <summary>Читает ЮЛ и его версии; удаление выполняется одной защищённой командой.</summary>
public static class JuridicalPersonData
{
    private static readonly DateTime MinDate = new(1980, 1, 1);
    private static readonly DateTime MaxDate = new(2050, 1, 1);

    /// <summary>Загружает новое ЮЛ, существующее лицо либо выбранную версию без записи.</summary>
    public static async Task<JuridicalPersonReadResult?> ReadAsync(DbManager db, int cardId, int? personId,
        bool editCard, int? areaId = null, CancellationToken cancellationToken = default)
    {
        if (cardId > 0)
        {
            var card = (await db.QueryRequiredAsync<CardRow>(SQLQueries.SELECT_JuridicalCard,
                new { CardId = cardId }, cancellationToken)).SingleOrDefault();
            if (card is null || personId.HasValue && card.PersonId != personId.Value) return null;
            var person = await ReadPersonAsync(db, card.PersonId, cancellationToken);
            if (person is null) return null;
            person.Card.WhatDo = SaveAction.РедактироватьКарточку;
            person.Card.КодКарточки = card.CardId;
            person.Card.От = card.StorageFrom == MinDate ? null : card.StorageFrom.Date;
            person.Card.До = card.StorageTo == MaxDate ? null : card.StorageTo.Date.AddDays(-1);
            person.Card.КодОргПравФормы = card.IncorporationFormId;
            person.Card.КраткоеНазваниеРус = card.ShortNameRus;
            person.Card.КраткоеНазваниеРусРП = card.ShortNameRusGenitive;
            person.Card.КраткоеНазваниеЛат = card.ShortNameLat;
            person.Card.ПолноеНазвание = card.FullName;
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
            if (editCard) result.Card.WhatDo = SaveAction.СоздатьКарточку;
            return result with { EditCard = editCard };
        }
        if (cardId != 0 || personId.HasValue) return null;
        return new(new JuridicalCardForSave
        {
            WhatDo = SaveAction.СоздатьЛицо,
            КодТерритории = areaId is > 0 ? areaId : (int)Территории.Российская_Федерация
        }, false, [], [], null, null, 0);
    }

    /// <summary>Удаляет не последнюю собственную версию ЮЛ без отдельной незащищённой проверки.</summary>
    public static async Task<PersonSaveOperationResult> DeleteAsync(DbManager persons, DbManager users,
        string? windowsPrincipal, int cardId, int personId, CancellationToken cancellationToken = default)
    {
        if (cardId <= 0 || personId <= 0) return new(PersonSaveStatus.Denied, 0, [], "Card");
        var currentUser = await Employee.GetCurrentWithRolesAsync(users, windowsPrincipal, cancellationToken);
        if (currentUser is not { Id: > 0 }) return new(PersonSaveStatus.Denied, 0, [], "Card");
        cancellationToken.ThrowIfCancellationRequested();
        var affected = await persons.RunDbAsync(SQLQueries.BATCH_JuridicalCardDelete, new { cardId, personId },
            connection => connection.ExecuteAsync(new CommandDefinition(SQLQueries.DELETE_JuridicalCard,
                new { CardId = cardId, PersonId = personId }, cancellationToken: cancellationToken)));
        return affected == 1
            ? new(PersonSaveStatus.Saved, personId, [], "Deleted")
            : new(PersonSaveStatus.Conflict, 0, [], "Card");
    }

    private static async Task<JuridicalPersonReadResult?> ReadPersonAsync(DbManager db, int personId,
        CancellationToken cancellationToken)
    {
        var row = (await db.QueryRequiredAsync<PersonRow>(SQLQueries.SELECT_JuridicalPerson,
            new { PersonId = personId }, cancellationToken)).SingleOrDefault();
        if (row is null) return null;
        var responsible = (await db.QueryRequiredAsync<int>(SQLQueries.SELECT_NaturalResponsibleIds,
            new { PersonId = personId }, cancellationToken)).ToArray();
        var types = (await db.QueryRequiredAsync<int>(SQLQueries.SELECT_NaturalTypeIds,
            new { PersonId = personId }, cancellationToken)).ToArray();
        return new(new JuridicalCardForSave
        {
            WhatDo = SaveAction.РедактироватьЛицо, КодЛица = row.PersonId, Кличка = row.Nickname,
            OriginalBank = new(row.Bik, row.Swift, row.CorrespondentAccount, row.RkcBik),
            КодБизнесПроекта = row.BusinessProjectId, КодТерритории = row.TerritoryId,
            ГосОрганизация = row.IsStateOrganization ? 1 : 0, БИК = row.Bik, ИНН = row.Inn,
            ОГРН = row.Ogrn, ОКПО = row.Okpo, КорСчет = row.CorrespondentAccount, БИКРКЦ = row.RkcBik,
            SWIFT = row.Swift, Примечание = row.Comment, Проверено = row.Verified
        }, false, responsible, types, row.ChangedBy, row.ChangedAt, row.AccessLevel);
    }

    private sealed class PersonRow
    {
        public int PersonId { get; set; }
        public string? Nickname { get; set; }
        public int? BusinessProjectId { get; set; }
        public int? TerritoryId { get; set; }
        public bool IsStateOrganization { get; set; }
        public string? Bik { get; set; }
        public string? Inn { get; set; }
        public string? Ogrn { get; set; }
        public string? Okpo { get; set; }
        public string? CorrespondentAccount { get; set; }
        public string? RkcBik { get; set; }
        public string? Swift { get; set; }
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
        public string? ShortNameRus { get; set; }
        public string? ShortNameRusGenitive { get; set; }
        public string? ShortNameLat { get; set; }
        public string? FullName { get; set; }
        public string? Okonh { get; set; }
        public string? Okved { get; set; }
        public string? Kpp { get; set; }
        public string? RwId { get; set; }
        public string? AddressLegal { get; set; }
        public string? AddressLegalLat { get; set; }
        public int CardCount { get; set; }
    }
}
