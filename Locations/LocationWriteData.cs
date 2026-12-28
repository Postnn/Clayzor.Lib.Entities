using System.Data.Common;
using Clayzor.Lib.DALC;
using Dapper;

namespace Clayzor.Lib.Entities.Locations;

/// <summary>Доступность изменения расположений для UI; окончательную проверку выполняют SQL-триггеры.</summary>
public sealed class LocationAccess
{
    /// <summary>Разрешено изменение через представление.</summary>
    public bool CanUpdate { get; set; }
}

/// <summary>Ошибка пользовательского правила Locations без подмены SQL-ошибки.</summary>
public sealed class LocationRuleException(string message) : InvalidOperationException(message);

/// <summary>Правила наименования расположения.</summary>
public static class LocationNameRules
{
    /// <summary>Нормализует название и применяет ограничения legacy.</summary>
    public static string Normalize(string? name)
    {
        var normalized = name?.Trim() ?? string.Empty;
        if (normalized.Length == 0)
            throw new LocationRuleException("Укажите наименование расположения.");
        if (normalized.Length > 50)
            throw new LocationRuleException("Наименование расположения не должно превышать 50 символов.");
        return normalized;
    }
}

/// <summary>Ограничения перемещения расположений.</summary>
public static class LocationMoveRules
{
    /// <summary>Требует розетку при перемещении рабочего места, как и триггер расположений.</summary>
    public static void RequireWorkplaceSocket(int workPlace, int socketCount)
    {
        if (workPlace == 1 && socketCount == 0)
            throw new LocationRuleException(
                "На расположении рабочего места должна быть розетка. Добавьте её или снимите признак «Рабочее место».");
    }
}

/// <summary>Запись расположений через существующие представления и SQL-триггеры.</summary>
public static class LocationWriteData
{
    private sealed class ParentPaths
    {
        public string Path0 { get; set; } = "";
        public string Path1 { get; set; } = "";
    }

    /// <summary>Читает доступность изменения для UI.</summary>
    public static async Task<LocationAccess> ReadAccessAsync(DbManager db, CancellationToken ct) =>
        (await db.QueryRequiredAsync<LocationAccess>(SQLQueries.SELECT_LocationWriteAccess, null, ct)).Single();

    /// <summary>Создаёт расположение с уникальным названием среди соседних узлов.</summary>
    public static Task<int> CreateAsync(DbManager db, int? parentId, string? name, CancellationToken ct)
    {
        var normalized = LocationNameRules.Normalize(name);
        var parent = parentId is > 0 ? parentId : null;
        return WriteAsync(db, async (connection, transaction, token) =>
        {
            ParentPaths? paths = null;
            if (parent is not null)
            {
                paths = await Single<ParentPaths>(connection, transaction,
                    SQLQueries.SELECT_LocationParentPaths, new { ParentId = parent }, token);
                if (paths is null)
                    throw new LocationRuleException("Родительское расположение не найдено. Обновите дерево.");
            }
            await RequireUniqueAsync(connection, transaction, parent, -1, normalized, token);
            var path0 = paths is null ? normalized : normalized + "." + paths.Path0;
            var path1 = paths is null ? normalized : paths.Path1 + "/" + normalized;
            return await Scalar<int>(connection, transaction,
                SQLQueries.INSERT_Location, new { Name = normalized, ParentId = parent, Path0 = path0, Path1 = path1 }, token);
        }, ct);
    }

    /// <summary>Переименовывает расположение с проверкой исходного snapshot.</summary>
    public static Task RenameAsync(DbManager db, LocationDetails original, string? name, CancellationToken ct)
    {
        if (original.Id <= 0)
            throw new LocationRuleException("Корневое расположение нельзя переименовать.");
        var normalized = LocationNameRules.Normalize(name);
        return WriteAsync(db, async (connection, transaction, token) =>
        {
            await RequireUniqueAsync(connection, transaction, original.ParentId, original.Id, normalized, token);
            var affected = await connection.ExecuteWithSqlContextAsync(new CommandDefinition(
                SQLQueries.UPDATE_LocationName,
                new { original.Id, Name = normalized, OriginalName = original.Name, original.ParentId },
                transaction, cancellationToken: token));
            if (affected != 1)
                throw new LocationRuleException("Расположение было изменено другим пользователем. Обновите форму.");
            return original.Id;
        }, ct);
    }

    /// <summary>Переподчиняет расположение с проверкой snapshot, циклов и уникальности названия.</summary>
    public static Task<bool> ReparentAsync(DbManager db, int id, int? parentId, CancellationToken ct) =>
        ReparentCoreAsync(db,id,parentId,null,null,ct);

    /// <summary>Проверяет узлы жеста в транзакции до изменения родителя.</summary>
    public static Task<bool> ReparentAsync(DbManager db, LocationTreeRow source, LocationTreeRow? parent, CancellationToken ct) =>
        ReparentCoreAsync(db,source.Id,parent?.Id,source,parent,ct);

    private static Task<bool> ReparentCoreAsync(DbManager db, int id, int? parentId, LocationTreeRow? source,
        LocationTreeRow? destination, CancellationToken ct)
    {
        if (id <= 0)
            throw new LocationRuleException("Корневое расположение нельзя переместить.");
        if (id == parentId)
            throw new LocationRuleException("Расположение нельзя сделать дочерним для самого себя.");
        return WriteAsync(db, async (connection, transaction, token) =>
        {
            var current = await Single<LocationDetails>(connection, transaction,
                SQLQueries.SELECT_LocationDetails, new { Id = id }, token);
            if (current is null)
                throw new LocationRuleException("Расположение не найдено. Обновите дерево.");
            if (source != null)
            {
                foreach (var row in new[] { source, destination }.OfType<LocationTreeRow>())
                {
                    if (await Scalar<int>(connection,transaction,SQLQueries.LocationUnchanged,
                        new { row.Id,row.ParentId,L=row.Left,R=row.Right },token)!=1)
                        throw new LocationRuleException("Положение узла изменилось. Обновите дерево.");
                }
                if (current.ParentId == parentId) throw new LocationRuleException("Узел уже находится в указанной группе.");
            }
            if (current.ParentId == parentId) return true;
            await RequireMovableAsync(connection, transaction, current, token);
            if (parentId is not null)
            {
                var parent = await Single<LocationDetails>(connection, transaction,
                    SQLQueries.SELECT_LocationDetails, new { Id = parentId }, token);
                if (parent is null)
                    throw new LocationRuleException("Новое родительское расположение не найдено.");
                if (parent.Left > current.Left && parent.Right < current.Right)
                    throw new LocationRuleException("Расположение нельзя переместить в его потомка.");
            }
            await RequireUniqueAsync(connection, transaction, parentId, id, current.Name, token);
            var affected = await connection.ExecuteWithSqlContextAsync(new CommandDefinition(
                SQLQueries.UPDATE_LocationParent,
                new { Id = id, ParentId = parentId, OriginalParentId = current.ParentId },
                transaction, cancellationToken: token));
            if (affected != 1)
                throw new LocationRuleException("Расположение было изменено другим пользователем. Обновите дерево.");
            if (source != null && await Scalar<int>(connection,transaction,SQLQueries.LocationOrderValid,
                new { Id=id,ParentId=parentId,Width=source.Right-source.Left },token)!=1)
                throw new LocationRuleException("Новый родитель не подтверждён. Перенос отменён.");
            return true;
        }, ct);
    }

    /// <summary>Переставляет только относительно тех узлов, которые видел пользователь до подтверждения.</summary>
    public static Task<bool> ReorderAsync(DbManager db, LocationTreeRow source, LocationTreeRow target,
        LocationTreeRow anchor, bool after, CancellationToken ct)
    {
        const string changed = "Состав группы изменился. Проверьте обновлённое дерево.";
        if (source.Id <= 0 || target.Id <= 0 || anchor.Id <= 0 || source.Id == target.Id ||
            source.ParentId != target.ParentId || source.ParentId != anchor.ParentId || source.Left == anchor.Left)
            throw new LocationRuleException(changed);
        return WriteAsync(db, async (connection, transaction, token) =>
        {
            async Task<LocationTreeRow[]> Read() =>
                (await connection.QueryWithSqlContextAsync<LocationTreeRow>(new CommandDefinition(
                    SQLQueries.LocationOrderSnapshot, new { source.ParentId }, transaction, cancellationToken: token))).ToArray();
            var before = await Read();
            bool Matches(LocationTreeRow row) => before.Any(x => x.Id == row.Id && x.ParentId == row.ParentId &&
                x.Left == row.Left && x.Right == row.Right);
            if (!Matches(source) || !Matches(target) || !Matches(anchor)) throw new LocationRuleException(changed);
            var expected = before.Select(x => x.Id).ToList();
            expected.Remove(source.Id);
            var slot = expected.IndexOf(target.Id) + (after ? 1 : 0);
            if (slot != Array.FindIndex(before, x => x.Id == anchor.Id)) throw new LocationRuleException(changed);
            expected.Insert(slot, source.Id);
            var current = await Single<LocationDetails>(connection, transaction,
                SQLQueries.SELECT_LocationDetails, new { source.Id }, token);
            if (current == null || current.ParentId != source.ParentId || current.Left != source.Left || current.Right != source.Right)
                throw new LocationRuleException(changed);
            await RequireMovableAsync(connection, transaction, current, token);
            await connection.ExecuteWithSqlContextAsync(new CommandDefinition(SQLQueries.UPDATE_LocationOrder,
                new { source.Id, source.ParentId, NewL = anchor.Left, OldL = source.Left }, transaction, cancellationToken: token));
            var result = await Read();
            if (!expected.SequenceEqual(result.Select(x => x.Id)) ||
                await Scalar<int>(connection, transaction, SQLQueries.LocationOrderValid,
                    new { source.Id, source.ParentId, Width = source.Right - source.Left }, token) != 1)
                throw new LocationRuleException("База не подтвердила новый порядок. Перестановка отменена.");
            return true;
        }, ct);
    }

    /// <summary>Изменяет порядок расположения внутри текущего родителя по алгоритму legacy.</summary>
    public static Task<bool> ReorderAsync(DbManager db, int id, long newLeft, CancellationToken ct)
    {
        if (id <= 0)
            throw new LocationRuleException("Корневое расположение нельзя переместить.");
        return WriteAsync(db, async (connection, transaction, token) =>
        {
            var current = await Single<LocationDetails>(connection, transaction,
                SQLQueries.SELECT_LocationDetails, new { Id = id }, token);
            if (current is null)
                throw new LocationRuleException("Расположение не найдено. Обновите дерево.");
            if (current.Left == newLeft) throw new LocationRuleException("Позиция изменилась. Обновите дерево.");
            await RequireMovableAsync(connection, transaction, current, token);
            await connection.ExecuteWithSqlContextAsync(new CommandDefinition(
                SQLQueries.UPDATE_LocationOrder,
                new { Id = id, current.ParentId, NewL = newLeft, OldL = current.Left },
                transaction, cancellationToken: token));
            return true;
        }, ct);
    }

    /// <summary>Закрывает или открывает расположение.</summary>
    public static Task SetClosedAsync(DbManager db, int id, bool closed, CancellationToken ct)
    {
        if (id <= 0)
            throw new LocationRuleException("Корневое расположение нельзя закрыть.");
        return WriteAsync(db, async (connection, transaction, token) =>
        {
            await connection.ExecuteWithSqlContextAsync(new CommandDefinition(
                SQLQueries.UPDATE_LocationClosed, new { Id = id, Closed = closed }, transaction, cancellationToken: token));
            return id;
        }, ct);
    }

    /// <summary>Изменяет тип рабочего места.</summary>
    public static Task SetWorkPlaceAsync(DbManager db, int id, ТипыРабочихМест workPlace, CancellationToken ct)
    {
        if (id <= 0)
            throw new LocationRuleException("Корневое расположение нельзя изменить.");
        if (!Enum.IsDefined(workPlace))
            throw new LocationRuleException("Неизвестный тип рабочего места.");
        return WriteAsync(db, async (connection, transaction, token) =>
        {
            await connection.ExecuteWithSqlContextAsync(new CommandDefinition(
                SQLQueries.UPDATE_LocationWorkPlace, new { Id = id, WorkPlace = (int)workPlace },
                transaction, cancellationToken: token));
            return id;
        }, ct);
    }

    /// <summary>Изменяет признак офиса или отдельной серверной.</summary>
    public static Task SetOfficeAsync(DbManager db, int id, ТипыОфисов office, CancellationToken ct)
    {
        if (id <= 0)
            throw new LocationRuleException("Корневое расположение нельзя изменить.");
        if (!Enum.IsDefined(office))
            throw new LocationRuleException("Неизвестный признак офиса.");
        return WriteAsync(db, async (connection, transaction, token) =>
        {
            await connection.ExecuteWithSqlContextAsync(new CommandDefinition(
                SQLQueries.UPDATE_LocationOffice, new { Id = id, Office = (int)office },
                transaction, cancellationToken: token));
            return id;
        }, ct);
    }

    /// <summary>Изменяет территорию расположения после проверки допустимого типа.</summary>
    public static Task SetTerritoryAsync(DbManager db, int id, int? territoryId, CancellationToken ct)
    {
        if (id <= 0)
            throw new LocationRuleException("Корневое расположение нельзя изменить.");
        return WriteAsync(db, async (connection, transaction, token) =>
        {
            if (territoryId is not null && await Scalar<int>(connection, transaction,
                    SQLQueries.SELECT_LocationTerritoryAllowed, new { TerritoryId = territoryId }, token) != 1)
                throw new LocationRuleException("Выберите существующую территорию допустимого типа.");
            await connection.ExecuteWithSqlContextAsync(new CommandDefinition(
                SQLQueries.UPDATE_LocationTerritory, new { Id = id, TerritoryId = territoryId },
                transaction, cancellationToken: token));
            return id;
        }, ct);
    }

    private static async Task RequireMovableAsync(
        DbConnection connection, DbTransaction transaction, LocationDetails current, CancellationToken ct)
    {
        var socketCount = await Scalar<int>(connection, transaction,
            SQLQueries.SELECT_LocationSocketCount, new { LocationId = current.Id }, ct);
        LocationMoveRules.RequireWorkplaceSocket(current.WorkPlace, socketCount);
    }

    private static async Task RequireUniqueAsync(
        DbConnection connection, DbTransaction transaction, int? parentId, int excludeId, string name, CancellationToken ct)
    {
        if (await Scalar<int>(connection, transaction, SQLQueries.SELECT_LocationSiblingDuplicate,
                new { ParentId = parentId, ExcludeId = excludeId, Name = name }, ct) != 0)
            throw new LocationRuleException("Такое расположение уже существует. Введите другое наименование.");
    }

    private static async Task<T?> Single<T>(DbConnection connection, DbTransaction transaction,
        string sql, object parameters, CancellationToken ct) =>
        (await connection.QueryWithSqlContextAsync<T>(new CommandDefinition(
            sql, parameters, transaction, cancellationToken: ct))).SingleOrDefault();

    private static Task<T> Scalar<T>(DbConnection connection, DbTransaction transaction,
        string sql, object parameters, CancellationToken ct) =>
        connection.ExecuteScalarWithSqlContextAsync<T>(new CommandDefinition(
            sql, parameters, transaction, cancellationToken: ct))!;

    private static Task<T> WriteAsync<T>(DbManager db,
        Func<DbConnection, DbTransaction, CancellationToken, Task<T>> action, CancellationToken ct) =>
        db.RunDbAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction();
            try
            {
                var result = await action(connection, transaction, ct);
                transaction.Commit();
                return result;
            }
            catch
            {
                transaction.Rollback();
                throw;
            }
        });
}
