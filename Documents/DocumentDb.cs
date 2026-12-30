using System.Data;
using System.Data.Common;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;

namespace Clayzor.Lib.Entities.Documents;

/// <summary>Текущий сотрудник определяется хостом, без передачи идентификатора из формы.</summary>
public interface IDocumentActor
{
    /// <summary>Проверяет логин в DS_user. Вызывается заново перед каждой изменяющей командой.</summary>
    Task<Employee> CurrentAsync(CancellationToken ct);
    /// <summary>Повторная авторизация при изменении, в том числе для открытой формы.</summary>
    Task<Employee> VerifyAsync(CancellationToken ct) => CurrentAsync(ct);
}

/// <summary>Инфраструктура проверенного сотрудника. В компонент попадает только Employee.</summary>
public sealed class DocumentActor(DbManager users,Func<Task<string?>> principal) : IDocumentActor
{
    private Employee? _current;
    private string? _principal;

    /// <inheritdoc/>
    public async Task<Employee> CurrentAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (_current==null) return await VerifyAsync(ct);
        if (!string.Equals(await principal(),_principal,StringComparison.OrdinalIgnoreCase))
            throw new DocumentRuleException("Владелец формы изменился.",true);
        return _current;
    }

    /// <inheritdoc/>
    public async Task<Employee> VerifyAsync(CancellationToken ct)
    {
        var login=await principal();
        var employee=await Employee.GetCurrentWithRolesAsync(users,login,ct);
        if (employee is not { Id:>0 } || _current!=null &&
            (employee.Id!=_current.Id || !string.Equals(login,_principal,StringComparison.OrdinalIgnoreCase)))
            throw new DocumentRuleException("Не удалось подтвердить текущего сотрудника.",true);
        _principal=login;
        return _current=employee;
    }
}

/// <summary>Подключения одного экземпляра приложения. Область имён одинакова для всех типов.</summary>
public sealed record DocumentSources(DbManager Archive,DbManager Users,DbManager Persons,DbManager Resources,IDocumentActor Actor);

internal static class DocumentDb
{
    internal static Task<T> TransactionAsync<T>(DbManager db,string command,object parameters,
        Func<DbConnection,DbTransaction,Task<T>> work,CancellationToken ct) =>
        db.RunDbAsync<T>(command,parameters,async connection=>
        {
            ct.ThrowIfCancellationRequested();
            using var transaction=connection.BeginTransaction(IsolationLevel.Serializable);
            T result;
            try
            {
                result=await work(connection,transaction);
                ct.ThrowIfCancellationRequested();
            }
            catch(Exception failure)
            {
                try { transaction.Rollback(); }
                catch(Exception rollback)
                {
                    throw new DocumentWriteException("Откат не подтверждён.",true,new AggregateException(failure,rollback));
                }
                if (failure is DocumentRuleException or DocumentConflictException or DocumentWriteException) throw;
                throw new DocumentWriteException("Транзакция отменена.",false,failure);
            }
            try { transaction.Commit(); }
            catch(Exception failure)
            {
                // Commit мог дойти до сервера. Не повторять команду, не искать результат через SELECT.
                try { transaction.Rollback(); }
                catch(Exception rollback)
                {
                    throw new DocumentWriteException("Нет подтверждения записи.",true,new AggregateException(failure,rollback));
                }
                throw new DocumentWriteException("Нет подтверждения записи.",true,failure);
            }
            return result;
        });

    // Повторная проверка в открытой транзакции не входит повторно в шлюз DbManager.
    internal static Task<TablePermissions> Permissions(DbConnection db,DbTransaction tx,string table,CancellationToken ct) =>
        db.QuerySingleWithSqlContextAsync<TablePermissions>(new(SQLQueries.TableAccess,
            new { TableName=table,BrowseSource=table },tx,cancellationToken:ct));
}

/// <summary>Интеграция позиций конкретного типа в один контекст DS_doc, без отдельного подключения.</summary>
internal interface ISqlDocumentSection
{
    string Key { get; }
    Task<IDocumentSection> ReadAsync(DbConnection db,DbTransaction tx,int id,int actor,CancellationToken ct);
    Task<IReadOnlyList<RowReceipt>> WriteAsync(DbConnection db,DbTransaction tx,int id,int actor,IDocumentSection changes,CancellationToken ct);
}

/// <summary>Доказательство полноты финансовой выборки для конкретного источника, типа, документа и сотрудника.</summary>
internal interface ISqlFinancialVisibility
{
    Task<bool> IsCompleteAsync(DbConnection db,DbTransaction? tx,int type,int id,int actor,CancellationToken ct);
}

/// <summary>Проверка физических последствий в транзакции документа. После удаления метка ЭФ отсутствует.</summary>
internal interface ISqlRemovalProof
{
    Task<bool> CanRemoveAsync(DbConnection db,DbTransaction tx,int type,int id,int actor,
        DateTime? stamp,int[] images,CancellationToken ct);
}
