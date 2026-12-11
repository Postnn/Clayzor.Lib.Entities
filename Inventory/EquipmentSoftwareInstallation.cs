using System.ComponentModel.DataAnnotations.Schema;
using System.Data;
using System.Data.Common;
using Clayzor.Lib.DALC;
using Dapper;

namespace Clayzor.Lib.Entities.Inventory;

/// <summary>Запись установки программного обеспечения.</summary>
public sealed class EquipmentSoftwareInstallation
{
    /// <summary>Предел поля примечаний установки в legacy и существующем хранилище.</summary>
    public const int NotesMaxLength = 1000;

    /// <summary>Идентификатор записи установки.</summary>
    [Column(SoftwareInstallationColumns.КодОборудованияПО)]
    public int Id { get; set; }

    /// <summary>Идентификатор оборудования.</summary>
    [Column(EquipmentColumns.КодОборудования)]
    public int EquipmentId { get; set; }

    /// <summary>Идентификатор программного оборудования.</summary>
    [Column(SoftwareInstallationColumns.КодПО)]
    public int? SoftwareId { get; set; }

    /// <summary>Название программного обеспечения.</summary>
    [Column(SoftwareInstallationColumns.НазваниеПО)]
    public string SoftwareName { get; set; } = string.Empty;

    /// <summary>Дата установки.</summary>
    [Column(EquipmentPeriodColumns.От)]
    public DateTime? InstalledAt { get; set; }

    /// <summary>Включительная дата деинсталляции.</summary>
    [Column(EquipmentPeriodColumns.До)]
    public DateTime? UninstalledAt { get; set; }

    /// <summary>Установленная версия или модель.</summary>
    [Column(SoftwareInstallationColumns.Установлено)]
    public string Installed { get; set; } = string.Empty;

    /// <summary>Дистрибутив.</summary>
    [Column(SoftwareInstallationColumns.Дистрибутив)]
    public string Distribution { get; set; } = string.Empty;

    /// <summary>Примечания.</summary>
    [Column(EquipmentColumns.Примечания)]
    public string Notes { get; set; } = string.Empty;

    /// <summary>Признак деинсталляции.</summary>
    [Column(SoftwareInstallationColumns.Деинсталировано)]
    public byte IsUninstalled { get; set; }

    /// <summary>Идентификатор изменившего сотрудника.</summary>
    [Column(EquipmentColumns.Изменил)]
    public int ChangedById { get; set; }

    /// <summary>ФИО изменившего сотрудника.</summary>
    [Column(EquipmentPeriodColumns.ИзменилФИО)]
    public string ChangedByName { get; set; } = string.Empty;

    /// <summary>Время изменения.</summary>
    [Column(EquipmentColumns.Изменено)]
    public DateTime ChangedAt { get; set; }

    /// <summary>Проверяет обязательные поля и порядок дат.</summary>
    public string? Validate() => ValidateAll().FirstOrDefault();

    internal const string InstallationDateRequired = "Необходимо указать дату установки ПО!";
    internal const string InstalledProductRequired = "Необходимо указать какое ПО установлено!";
    internal const string DistributionRequired = "Необходимо указать где находится дистрибутив!";
    internal const string InstallationDateAfterUninstall = "Дата установки ПО не может быть больше даты его деинсталляции!";

    /// <summary>Собирает все применимые ошибки установки ПО.</summary>
    public IReadOnlyList<string> ValidateAll()
    {
        var errors = new List<string>();
        if (InstalledAt is null)
            errors.Add(InstallationDateRequired);
        if (SoftwareId is null or <= 0 || string.IsNullOrWhiteSpace(Installed))
            errors.Add(InstalledProductRequired);
        if (string.IsNullOrWhiteSpace(Distribution))
            errors.Add(DistributionRequired);
        if (InstalledAt?.Date > UninstalledAt?.Date)
            errors.Add(InstallationDateAfterUninstall);
        return errors;
    }

    /// <summary>Добавляет или обновляет запись с эксклюзивной датой деинсталляции.</summary>
    public async Task SaveAsync(DbManager db)
    {
        var sql = Id == 0 ? SQLQueries.INSERT_ОборудованиеПО : SQLQueries.UPDATE_ID_ОборудованиеПО;
        var affectedRows = await db.ExecuteAsync(sql, WriteParameters(), commandType: CommandType.Text);
        if (affectedRows != 1)
            throw new InvalidOperationException(
                "Установка ПО была изменена или удалена другим пользователем. Обновите данные и повторите операцию.");
    }

    internal async Task<int> SaveEnlistedAsync(DbConnection connection, DbTransaction transaction, CancellationToken ct)
    {
        var sql = Id == 0 ? SQLQueries.INSERT_ОборудованиеПОEnlisted : SQLQueries.UPDATE_ID_ОборудованиеПОEnlisted;
        var proof = await connection.QuerySingleOrDefaultWithSqlContextAsync<SoftwareWriteProof>(new CommandDefinition(sql, WriteParameters(), transaction,
            commandType: CommandType.Text, cancellationToken: ct));
        var result = proof?.ConfirmedInstallationId;
        if (result == 0)
            throw new EquipmentSoftwareWriteRejectedException(
                "Состояние установки ПО изменилось или база не подтвердила запись. Обновите данные.");
        if (result is not > 0 || Id > 0 && result != Id)
            throw new InvalidOperationException("База не подтвердила точный идентификатор установки ПО.");
        return result.Value;
    }

    private sealed class SoftwareWriteProof
    {
        /// <summary>Ключ проверенной сохранённой установки или 0 при доказанном отказе.</summary>
        public int? ConfirmedInstallationId { get; set; }
    }

    private object WriteParameters() => new
    {
        КодОборудованияПО = Id,
        КодОборудования = EquipmentId,
        ИсходныйКодОборудования = EquipmentId,
        ИсходноеИзменено = ChangedAt,
        КодПО = SoftwareId,
        От = InstalledAt?.Date,
        До = UninstalledAt?.Date,
        Установлено = Installed,
        Дистрибутив = Distribution,
        Примечания = Notes ?? string.Empty,
    };
}

internal sealed class EquipmentSoftwareWriteRejectedException(string message) : InvalidOperationException(message);
