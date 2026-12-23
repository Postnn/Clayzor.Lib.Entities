using Clayzor.Lib.DALC;
using Dapper;
using Microsoft.Data.SqlClient;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Результат независимого сохранения настроек.</summary>
public sealed record PersonSettingsSaveResult(IReadOnlyList<string> Saved, string? FailedName, SqlException? Error)
{
    /// <summary>Все изменения подтверждены.</summary>
    public bool Success => FailedName == null;
}

/// <summary>Читает и сохраняет личные настройки Persons только через DS_user.</summary>
public static class PersonSettingsData
{
    /// <summary>Загружает разрешённые настройки текущего сотрудника и CLID.</summary>
    public static async Task<PersonEditorPreferences> LoadAsync(DbManager db, int clid, CancellationToken cancellationToken = default)
    {
        if (clid < 0) throw new ArgumentOutOfRangeException(nameof(clid));
        var rows = await db.QueryRequiredAsync<PersonPreferenceRow>(SQLQueries.SELECT_PersonPreferences,
            new { Clid = clid }, cancellationToken);
        return PersonPreferenceReader.Read(rows);
    }

    /// <summary>Сохраняет только изменения, останавливается на первой ошибке и сохраняет её имя.</summary>
    public static async Task<PersonSettingsSaveResult> SaveAsync(DbManager db, int clid,
        PersonEditorPreferences original, PersonEditorPreferences current, CancellationToken cancellationToken = default)
    {
        if (clid < 0) throw new ArgumentOutOfRangeException(nameof(clid));
        current.Validate();
        var saved = new List<string>();
        foreach (var change in current.Changes(original))
        {
            try
            {
                var parameters = new { Clid = clid, change.Name, change.Value };
                await db.RunDbAsync(SQLQueries.INSERT_PersonPreference, parameters, async connection =>
                {
                    try
                    {
                        return await connection.ExecuteAsync(new CommandDefinition(
                            SQLQueries.INSERT_PersonPreference, parameters, cancellationToken: cancellationToken));
                    }
                    catch (SqlException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw new OperationCanceledException(cancellationToken);
                    }
                });
                saved.Add(change.Name);
            }
            catch (SqlException error)
            {
                return new(saved, change.Name, error);
            }
        }
        return new(saved, null, null);
    }
}
