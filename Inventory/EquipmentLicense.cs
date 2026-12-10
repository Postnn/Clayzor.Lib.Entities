using System.ComponentModel.DataAnnotations.Schema;
using System.Data;
using System.Data.Common;
using Clayzor.Lib.DALC;
using Dapper;

namespace Clayzor.Lib.Entities.Inventory;

/// <summary>Лицензия оборудования с включительной датой окончания в UI.</summary>
public sealed class EquipmentLicense
{
    /// <summary>Идентификатор оборудования.</summary>
    [Column(EquipmentColumns.КодОборудования)]
    public int EquipmentId { get; set; }

    /// <summary>Тип лицензирования.</summary>
    [Column(LicenseColumns.КодТипаЛицензирования)]
    public int? LicenseTypeId { get; set; }

    /// <summary>Название типа лицензирования.</summary>
    [Column(LicenseColumns.ТипЛицензирования)]
    public string LicenseTypeName { get; set; } = string.Empty;

    /// <summary>Номер лицензиата.</summary>
    [Column(LicenseColumns.НомерЛицензиата)]
    public string LicenseeNumber { get; set; } = string.Empty;

    /// <summary>URL проверки лицензии.</summary>
    [Column(LicenseColumns.URLПроверкиЛицензии)]
    public string VerificationUrl { get; set; } = string.Empty;

    /// <summary>Количество серверов.</summary>
    [Column(LicenseColumns.КоличествоСерверов)]
    public int? ServerCount { get; set; }

    /// <summary>Количество клиентов.</summary>
    [Column(LicenseColumns.КоличествоКлиентов)]
    public int? ClientCount { get; set; }

    /// <summary>Начало действия.</summary>
    [Column(LicenseColumns.ДействуетОт)]
    public DateTime? DateFrom { get; set; }

    /// <summary>Включительная дата окончания.</summary>
    [Column(LicenseColumns.ДействуетДо)]
    public DateTime? DateTo { get; set; }

    /// <summary>Дистрибутив.</summary>
    [Column(LicenseColumns.Дистрибутив)]
    public string Distribution { get; set; } = string.Empty;

    /// <summary>Идентификатор изменившего сотрудника.</summary>
    [Column(EquipmentColumns.Изменил)]
    public int ChangedById { get; set; }

    /// <summary>ФИО изменившего сотрудника.</summary>
    [Column(EquipmentPeriodColumns.ИзменилФИО)]
    public string ChangedByName { get; set; } = string.Empty;

    /// <summary>Время изменения.</summary>
    [Column(EquipmentColumns.Изменено)]
    public DateTime ChangedAt { get; set; }

    /// <summary>Признак существования лицензии на момент открытия редактора.</summary>
    [NotMapped]
    public bool ExpectedExisting { get; set; }

    /// <summary>Очищает поля, скрытые выбранным типом лицензии.</summary>
    public void ApplyTypeRules(LicenseType type)
    {
        LicenseTypeId = type.Id;
        LicenseTypeName = type.Name;
        if (type.Resale > 0)
            LicenseeNumber = string.Empty;
        if (type.Temporary == 0)
        {
            DateFrom = null;
            DateTo = null;
        }
    }

    /// <summary>Проверяет обязательные поля по типу лицензии.</summary>
    public string? Validate(LicenseType? type) => ValidateAll(type).FirstOrDefault();

    /// <summary>Собирает все применимые ошибки для выбранного типа лицензии.</summary>
    public IReadOnlyList<string> ValidateAll(LicenseType? type)
    {
        if (type is null || LicenseTypeId != type.Id)
            return ["Необходимо указать тип лицензирования!"];
        var errors = new List<string>();
        if (type.Resale == 0 && string.IsNullOrWhiteSpace(LicenseeNumber))
            errors.Add("Необходимо указать номер лицензиата!");
        if (type.Temporary > 0 && DateFrom is null)
            errors.Add("Необходимо указать дату начала действия лицензии!");
        if (type.Temporary > 0 && DateTo is null)
            errors.Add("Необходимо указать дату окончания действия лицензии!");
        if (DateFrom?.Date > DateTo?.Date)
            errors.Add("Дата начала действия лицензии не может быть больше даты ее окончания!");
        if (ServerCount is null)
            errors.Add("Необходимо указать количество серверов!");
        if (ServerCount < 0)
            errors.Add("Количество серверов не может быть отрицательным.");
        if (ClientCount is null || ClientCount == 0)
            errors.Add("Необходимо указать количество клиентов!");
        if (ClientCount < 0)
            errors.Add("Количество клиентов не может быть отрицательным.");
        return errors;
    }

    /// <summary>Добавляет или обновляет лицензию оборудования.</summary>
    public Task SaveAsync(DbManager db) => db.ExecuteAsync(SQLQueries.UPDATE_Soft, WriteParameters(), commandType: CommandType.Text);

    internal async Task<int> SaveEnlistedAsync(DbConnection connection, DbTransaction transaction, CancellationToken ct)
    {
        var proof = await connection.QuerySingleOrDefaultWithSqlContextAsync<LicenseWriteProof>(new CommandDefinition(
            SQLQueries.UPDATE_SoftEnlisted, WriteParameters(), transaction, commandType: CommandType.Text, cancellationToken: ct));
        if (proof?.ConfirmedEquipmentId == 0)
            throw new EquipmentLicenseWriteRejectedException("Лицензия изменилась или база не подтвердила запись. Обновите данные.");
        if (proof?.ConfirmedEquipmentId is not > 0 || proof.ConfirmedEquipmentId != EquipmentId)
            throw new InvalidOperationException("База не подтвердила точный ключ лицензии оборудования.");
        return EquipmentId;
    }

    private sealed class LicenseWriteProof
    {
        /// <summary>Подтверждённый код оборудования или 0 при доказанном отказе.</summary>
        public int? ConfirmedEquipmentId { get; set; }
    }

    private object WriteParameters() => new
    {
        КодОборудования = EquipmentId,
        ОжидаетсяСуществующий = ExpectedExisting ? 1 : 0,
        ИсходноеИзменено = ExpectedExisting ? ChangedAt : (DateTime?)null,
        КодТипаЛицензирования = LicenseTypeId,
        НомерЛицензиата = LicenseeNumber ?? string.Empty,
        URLПроверкиЛицензии = VerificationUrl ?? string.Empty,
        КоличествоСерверов = ServerCount,
        КоличествоКлиентов = ClientCount,
        ДействуетОт = DateFrom?.Date,
        ДействуетДо = DateTo?.Date.AddDays(1),
        Дистрибутив = Distribution ?? string.Empty,
    };
}

internal sealed class EquipmentLicenseWriteRejectedException(string message) : InvalidOperationException(message);
