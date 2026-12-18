using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Entities.Inventory;

/// <summary>Строка списка оригиналов без двоичных данных.</summary>
public sealed class EmployeePhotoEntry
{
    /// <summary>Код фотографии.</summary>
    public int Id { get; set; }
    /// <summary>Дата съёмки.</summary>
    public DateTime Taken { get; set; }
    /// <summary>Дата изменения.</summary>
    public DateTime ChangedAt { get; set; }
    /// <summary>Код автора.</summary>
    public int ChangedBy { get; set; }
    /// <summary>Имя автора.</summary>
    public string? Editor { get; set; }
}

/// <summary>Сведения о сотруднике и состоянии его миниатюры.</summary>
public sealed class EmployeePhotoAlbum
{
    /// <summary>Код сотрудника.</summary>
    public int Id { get; set; }
    /// <summary>Сотрудник.</summary>
    public string? Name { get; set; }
    /// <summary>Код организации.</summary>
    public int? CompanyId { get; set; }
    /// <summary>Организация.</summary>
    public string? Company { get; set; }
    /// <summary>Момент изменения миниатюры.</summary>
    public DateTime? MiniChangedAt { get; set; }
    /// <summary>Код автора миниатюры.</summary>
    public int? MiniChangedBy { get; set; }
    /// <summary>Автор миниатюры.</summary>
    public string? MiniEditor { get; set; }
    /// <summary>Доступность добавления по матрице V4.</summary>
    public bool CanAdd { get; set; }
    /// <summary>Общий сотрудник.</summary>
    public bool IsGroup { get; set; }
    /// <summary>Область записи оригиналов.</summary>
    public bool OriginalAllowed { get; set; }
    /// <summary>Можно открыть редактор оригинала и отправить файл на сохранение.</summary>
    public bool CanUploadOriginal => CanAdd && !IsGroup && OriginalAllowed;

    /// <summary>Область записи миниатюр.</summary>
    public bool MiniAllowed { get; set; }

    /// <summary>Данные для подсказки миниатюры.</summary>
    public string? MiniTitle => MiniChangedAt is { } time
        ? $"Изменил: {(string.IsNullOrWhiteSpace(MiniEditor) ? $"#{MiniChangedBy}" : MiniEditor)} {time:dd.MM.yyyy}"
        : null;

    /// <summary>Сотрудник и эффективные права оператора в текущем SQL-сеансе.</summary>
    public static async Task<EmployeePhotoAlbum?> ReadAsync(DbManager db, int id, CancellationToken ct = default) =>
        (await db.QueryRequiredAsync<EmployeePhotoAlbum>(SQLQueries.SELECT_EmployeePhotoAccess, new { Id = id }, ct)).SingleOrDefault();

    /// <summary>Загружает оригиналы в порядке убывания кода.</summary>
    public async Task<EmployeePhotoEntry[]> EntriesAsync(DbManager db, CancellationToken ct = default) =>
        (await db.QueryRequiredAsync<EmployeePhotoEntry>(SQLQueries.SELECT_EmployeePhotoList, new { Id }, ct)).ToArray();

    /// <summary>Отбирает действующих сотрудников с оригиналами для списка миниатюр.</summary>
    public static Task<IEnumerable<EmployeePhotoAlbum>> ListAsync(DbManager db, CancellationToken ct = default) =>
        db.QueryRequiredAsync<EmployeePhotoAlbum>(SQLQueries.SELECT_EmployeesWithPhotos, cancellationToken: ct);

    /// <summary>Повторно проверяет полномочия непосредственно перед добавлением оригинала.</summary>
    public static async Task AddAsync(DbManager db, string? login, int id, DateTime taken, byte[] bytes)
    {
        if (await Employee.GetCurrentAsync(db, login) == null ||
            await ReadAsync(db, id) is not { CanUploadOriginal: true })
            throw new UnauthorizedAccessException("Нет прав на добавление фотографии сотрудника.");
        await db.ExecuteAsync(SQLQueries.SP_EmployeePhotoInsert,
            new { КодСотрудника = id, ДатаФотографирования = taken.Date, Фотография = bytes });
    }

    /// <summary>Повторно проверяет права и принадлежность оригинала перед обновлением миниатюры.</summary>
    public static async Task SaveMiniAsync(DbManager db, string? login, int id, int photoId, byte[] bytes)
    {
        if (await Employee.GetCurrentAsync(db, login) == null ||
            await ReadAsync(db, id) is not { IsGroup: false, MiniAllowed: true } ||
            await EmployeePhoto.ReadAsync(db, id, photoId, false) is not { Bytes.Length: > 0 })
            throw new UnauthorizedAccessException("Нет доступа к фотографии сотрудника.");
        await db.ExecuteAsync(SQLQueries.SP_EmployeeThumbnailUpsert, new { КодСотрудника = id, Фотография = bytes });
    }
}
