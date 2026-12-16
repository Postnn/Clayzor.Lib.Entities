using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;

namespace Clayzor.Lib.Entities.Persons;

/// <summary>Поколение чтения устарело после смены лица или нового запроса.</summary>
public sealed class PersonAccessChangedException : InvalidOperationException
{
    /// <summary>Создаёт отказ для устаревшего контекста.</summary>
    public PersonAccessChangedException() : base("Контекст лица изменился. Повторите действие с актуальными данными.") { }
}

/// <summary>Изолирует чтения прав по лицу и повторно проверяет их перед серверной операцией.</summary>
public sealed class PersonAccessGuard : IDisposable
{
    private readonly DbManager _persons;
    private readonly DbManager _users;
    private readonly string? _windowsPrincipal;
    private long _generation;
    private int _personId;
    private CancellationTokenSource? _pending;
    private bool _disposed;

    /// <summary>Создаёт guard с независимыми подключениями Справочников и Инвентаризации.</summary>
    public PersonAccessGuard(DbManager persons, DbManager users, string? windowsPrincipal)
    {
        _persons = persons;
        _users = users;
        _windowsPrincipal = windowsPrincipal;
    }

    /// <summary>Читает свежего сотрудника и только необходимые права на лицо.</summary>
    public async Task<PersonAccessContext> ReadAsync(int personId, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var generation = Interlocked.Increment(ref _generation);
        _personId = personId;
        var pending = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _pending?.Cancel();
        _pending?.Dispose();
        _pending = pending;
        try
        {
            var employee = await Employee.GetCurrentWithRolesAsync(_users, _windowsPrincipal, pending.Token);
            EnsureCurrent(generation);
            if (employee is not { Id: > 0 })
                return new(null, new(personId, PersonAccessLevel.None, false), generation);
            var snapshot = await PersonAccessData.ReadSnapshotAsync(_persons, personId, pending.Token);
            EnsureCurrent(generation);
            return new(employee, snapshot ?? new(personId, PersonAccessLevel.None, false), generation);
        }
        catch (OperationCanceledException) when (generation != _generation && !cancellationToken.IsCancellationRequested)
        {
            throw new PersonAccessChangedException();
        }
        finally
        {
            if (generation == _generation)
            {
                _pending = null;
                pending.Dispose();
            }
        }
    }

    /// <summary>Повторно читает права и выполняет действие только для актуального разрешения.</summary>
    public async Task<bool> RunIfCurrentAsync(PersonAccessContext expected,
        Func<PersonAccessContext, bool> allowed, Func<CancellationToken, Task> action,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (expected.Generation != _generation || expected.Snapshot.PersonId != _personId || expected.CurrentUser is not { Id: > 0 })
            return false;
        var fresh = await ReadAsync(expected.Snapshot.PersonId, cancellationToken);
        if (!allowed(fresh)) return false;
        await action(cancellationToken);
        return true;
    }

    private void EnsureCurrent(long generation)
    {
        if (generation != _generation) throw new PersonAccessChangedException();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _pending?.Cancel();
        _pending?.Dispose();
        _pending = null;
    }
}
