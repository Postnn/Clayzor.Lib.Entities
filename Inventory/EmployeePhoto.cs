using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Entities.Inventory;

/// <summary>Оригинал либо миниатюра вместе с владельцем и временем изменения.</summary>
public sealed class EmployeePhoto
{
    /// <summary>Код владельца.</summary>
    public int EmployeeId { get; set; }
    /// <summary>Признак общего сотрудника для выбора заглушки.</summary>
    public bool IsGroup { get; set; }
    /// <summary>Дата изменения в UTC.</summary>
    public DateTime? Modified { get; set; }
    /// <summary>Содержимое изображения.</summary>
    public byte[]? Bytes { get; set; }

    /// <summary>При задании обоих ключей проверяет принадлежность фотографии сотруднику.</summary>
    public static async Task<EmployeePhoto?> ReadAsync(DbManager db, int? employeeId, int? photoId, bool mini,
        CancellationToken ct = default)
    {
        if (employeeId is null && photoId is null || employeeId is <= 0 || photoId is <= 0)
            return null;
        return (await db.QueryRequiredAsync<EmployeePhoto>(SQLQueries.SELECT_EmployeePhoto,
            new { EmployeeId = employeeId, PhotoId = photoId, Mini = mini }, ct)).SingleOrDefault();
    }
}
