namespace Clayzor.Lib.Entities.Stores;

/// <summary>Код режима хранения V4 и текст. Отсутствие объекта означает выключенное условие.</summary>
public sealed record StoreText(int Mode, string Value);

/// <summary>Включение, исключение, наличие или отсутствие связи.</summary>
public sealed record StoreList(int Mode, int[] Ids);

/// <summary>Календарный день и режим срока действия.</summary>
public sealed record StoreValidity(int Mode, DateOnly? Day);

/// <summary>Пятнадцать независимых условий. Query содержит только идентификаторы условий.</summary>
public sealed record StoreFilter(StoreText? Text = null, StoreList? Store = null, StoreValidity? Valid = null,
    StoreList? Type = null, StoreList? Storage = null, StoreText? Name = null, StoreText? Iban = null,
    StoreList? Keeper = null, StoreList? Manager = null, StoreList? ManagerDepartment = null,
    StoreList? Resource = null, StoreList? Agreement = null, StoreText? Department = null,
    StoreText? Description = null, int[]? Query = null, string Sort = "");
