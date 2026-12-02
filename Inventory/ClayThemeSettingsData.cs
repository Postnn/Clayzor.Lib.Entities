using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.DynamicGrid;

namespace Clayzor.Lib.Entities.Inventory;

/// <summary>Общий параметр оформления в личном пространстве настроек Инвентаризации.</summary>
public static class ClayThemeSettingsData
{
    /// <summary>Единый параметр темы в личных настройках сотрудника.</summary>
    public const string Parameter = "ClayTheme";

    /// <summary>Единый параметр плотности в личных настройках сотрудника.</summary>
    public const string DensityParameter = "ClayDensity";


    private const string View = "vwНастройки";
    private const int ApplicationIndependentClient = 0;
    private const int PersonalSetting = 0;
    private static readonly ClayGridSchemaMap Schema = new();
    private static readonly string LoadSql = QualifyView(ClayGridUserParamsData.BuildLoadSql(View, Schema, 1));
    private static readonly string InsertSql = QualifyView(ClayGridUserParamsData.BuildInsertSql(View, Schema));

    /// <summary>Читает личную тему текущего SQL-пользователя через штатное представление настроек.</summary>
    public static Task<string?> LoadAsync(DbManager db, CancellationToken cancellationToken) =>
        LoadValueAsync(db, Parameter, cancellationToken);

    /// <summary>Читает личную плотность текущего SQL-пользователя.</summary>
    public static Task<string?> LoadDensityAsync(DbManager db, CancellationToken cancellationToken) =>
        LoadValueAsync(db, DensityParameter, cancellationToken);

    /// <summary>Сохраняет тему штатным INSERT-upsert и подтверждает результат контрольным чтением.</summary>
    public static Task SaveAsync(DbManager db, string value, CancellationToken cancellationToken) =>
        SaveValueAsync(db, Parameter, value, cancellationToken);

    /// <summary>Сохраняет плотность штатным INSERT-upsert и подтверждает результат контрольным чтением.</summary>
    public static Task SaveDensityAsync(DbManager db, string value, CancellationToken cancellationToken) =>
        SaveValueAsync(db, DensityParameter, value, cancellationToken);

    private static async Task<string?> LoadValueAsync(
        DbManager db, string parameter, CancellationToken cancellationToken)
    {
        var rows = await db.QueryRequiredAsync<(string Name, string Value)>(LoadSql,
            new { clid = ApplicationIndependentClient, shid = PersonalSetting, n0 = parameter }, cancellationToken);
        return rows.SingleOrDefault().Value;
    }

    private static async Task SaveValueAsync(
        DbManager db, string parameter, string value, CancellationToken cancellationToken)
    {
        await DynamicSql.ExecuteAsync(db, InsertSql,
            new { clid = ApplicationIndependentClient, shid = PersonalSetting, name = parameter, value }, cancellationToken);

        // В том числе обнаруживает молчаливый отказ триггера для незарегистрированного параметра.
        if (!string.Equals(await LoadValueAsync(db, parameter, cancellationToken), value, StringComparison.Ordinal))
            throw new InvalidOperationException($"Триггер не подтвердил сохранение параметра {parameter}.");
    }

    private static string QualifyView(string sql) => sql.Replace($"[{View}]", $"[dbo].[{View}]", StringComparison.Ordinal);
}
