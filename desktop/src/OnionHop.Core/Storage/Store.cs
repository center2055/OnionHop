using System.Collections.Immutable;

namespace OnionHop.Core.Storage;

/// <summary>
/// Something the user has set, in memory and on the disk. A change counts at once and is written in the background, one
/// save after the other. Each save first reads what is on the disk and then puts only our own changes on top, so the app
/// and the command line do not undo each other's work.
/// </summary>
public sealed class Store<T> : IAsyncDisposable where T : class, IEquatable<T>
{
    private readonly FolderLock _folder;
    private readonly Func<T?> _load;
    private readonly Action<T> _save;
    private readonly Action<string> _log;
    private readonly Lock _gate = new();
    private T _current;
    private ImmutableList<Func<T, T>> _waiting = [];
    private Task<bool> _saving = Task.FromResult(true);

    // Many changes at once are one save. Without this a full disk would make the end of the program wait for each of them.
    private bool _isSaveWaiting;

    /// <summary>Always gives something to work with: nothing on the disk may stop the start.</summary>
    /// <param name="folder">Held while something is written. Whoever makes this holds it too, if that is possible.</param>
    /// <param name="empty">Used if the disk gives nothing.</param>
    /// <param name="load">Reads what is on the disk. Null: nothing there that could be used.</param>
    /// <param name="save">Writes it. May throw what files throw.</param>
    /// <param name="log">Gets no values.</param>
    internal Store(FolderLock folder, T empty, Func<T?> load, Action<T> save, Action<string> log)
    {
        _folder = folder;
        _load = load;
        _save = save;
        _log = log;
        try
        {
            _current = load() ?? empty;
        }
        catch (Exception error) when (SafeFile.IsFromDisk(error))
        {
            log($"What was saved cannot be read right now ({error.GetType().Name}), so OnionHop starts without it.");
            _current = empty;
        }
    }

    /// <summary>
    /// Comes on any thread, also when another program has changed something. Look at <see cref="Current"/> then: two changes
    /// on two threads can be announced in the wrong order, but the last look always finds the newest value.
    /// </summary>
    public event Action? Changed;

    public T Current
    {
        get
        {
            lock (_gate) return _current;
        }
    }

    /// <summary>
    /// Works from every thread and never waits for the disk.
    /// </summary>
    /// <param name="change">
    /// Can be called again later on a newer value, with other entries in another order. So it must do nothing but give back
    /// the changed one, look for an entry by its name or id, and never throw.
    /// </param>
    public void Update(Func<T, T> change)
    {
        T next;
        lock (_gate)
        {
            next = change(_current);
            if (next.Equals(_current)) return;
            _current = next;
            _waiting = _waiting.Add(change);
            if (!_isSaveWaiting) _saving = SaveAsync(_saving);
            _isSaveWaiting = true;
        }

        Changed?.Invoke();
    }

    /// <summary>Waits until everything is on the disk. False: it could not be written, and the next save tries again.</summary>
    public Task<bool> SavedAsync()
    {
        lock (_gate) return _saving = SaveAsync(_saving);
    }

    public async ValueTask DisposeAsync() => await SavedAsync().ConfigureAwait(false);

    private async Task<bool> SaveAsync(Task before)
    {
        // Also leaves the lock of the caller, before anything here can take long.
        await before.ConfigureAwait(ConfigureAwaitOptions.ForceYielding | ConfigureAwaitOptions.SuppressThrowing);
        ImmutableList<Func<T, T>> ours;
        lock (_gate)
        {
            ours = _waiting;
            _isSaveWaiting = false;
        }

        if (ours.IsEmpty) return true;

        var saved = Current;
        Exception? problem = null;
        try
        {
            using var turn = await _folder.EnterAsync().ConfigureAwait(false);
            await _folder.PatientlyAsync(() => (problem = TrySave(ours, out saved)) is null).ConfigureAwait(false);
        }
        catch (Exception error) when (SafeFile.IsFromDisk(error))
        {
            problem = error;
        }

        if (problem is not null)
        {
            _log($"A change could not be saved ({problem.GetType().Name}). The next change tries it again.");
            return false;
        }

        T next;
        lock (_gate)
        {
            _waiting = _waiting.RemoveRange(0, ours.Count);
            next = With(_waiting, saved);
            if (next.Equals(_current)) return true;
            _current = next;
        }

        Changed?.Invoke();
        return true;
    }

    /// <summary>Null: it is on the disk.</summary>
    private Exception? TrySave(ImmutableList<Func<T, T>> ours, out T saved)
    {
        saved = Current;
        try
        {
            // If the file was deleted or damaged meanwhile, everything we know is written again.
            if (_load() is { } others) saved = With(ours, others);
            _save(saved);
            return null;
        }
        catch (Exception error) when (SafeFile.IsFromDisk(error))
        {
            return error;
        }
    }

    private static T With(ImmutableList<Func<T, T>> changes, T value) => changes.Aggregate(value, (current, change) => change(current));
}
