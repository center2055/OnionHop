using System.Diagnostics;
using OnionHop.Core;

namespace OnionHop.App.Start;

internal enum Entry
{
    /// <summary>No other OnionHop is there.</summary>
    First,

    /// <summary>Another OnionHop has done what this start was for.</summary>
    Done,

    /// <summary>Another OnionHop is there, but it does not answer.</summary>
    NoAnswer,
}

/// <summary>
/// Each user has one OnionHop. A second start shows the window of the first one. 3.x and V4 have the same names for this,
/// so they also find each other. Everything here belongs to the first thread of the program, because a mutex belongs to a
/// thread, and waits, because there is no window yet.
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    /// <summary>An empty line. Every OnionHop only closes the pipe after it, so it asks whether one is there.</summary>
    private const string Knock = "";

    private readonly string _pipe;
    private readonly TimeSpan _patience;
    private readonly Mutex _mutex;
    private readonly CancellationTokenSource _stop = new();
    private Task _listening = Task.CompletedTask;
    private bool _isOurs;

    /// <param name="mutex">Its name.</param>
    /// <param name="pipe">Its name.</param>
    /// <param name="patience">How long an OnionHop that is busy has time to answer.</param>
    public SingleInstance(string mutex, string pipe, TimeSpan patience)
    {
        (_pipe, _patience) = (pipe, patience);

        // On Linux and macOS a name counts for one login session only, if nobody says it otherwise.
        _mutex = OperatingSystem.IsWindows()
            ? new Mutex(initiallyOwned: true, mutex, out _isOurs)
            : new Mutex(initiallyOwned: true, mutex, new NamedWaitHandleOptions { CurrentUserOnly = true, CurrentSessionOnly = false }, out _isOurs);
    }

    /// <summary>A quarter of a second for a start of the real program.</summary>
    private TimeSpan Glance => _patience / 40;

    public static SingleInstance OfThisUser() => new(Contracts.SingleInstance.Mutex, Contracts.SingleInstance.Pipe, TimeSpan.FromSeconds(10));

    /// <summary>For a start that wants to open OnionHop.</summary>
    /// <param name="isInTray">
    /// Without the window, as at the logon. Then the other one shows nothing, and a second sign helps nobody, also when the
    /// other one hangs.
    /// </param>
    public Entry Open(bool isInTray = false)
    {
        if (!isInTray) return Tell(Contracts.SingleInstance.ShowMessage);
        return Tell(Knock) == Entry.First ? Entry.First : Entry.Done;
    }

    /// <summary>For a start that wants the other one to end. Done only when it is gone.</summary>
    /// <param name="patience">How long the other one may need to undo its connection.</param>
    public Entry ShutDownOther(TimeSpan patience)
    {
        var entry = Tell(Contracts.SingleInstance.ShutdownMessage);
        return entry == Entry.Done && !TakeMutex(patience) ? Entry.NoAnswer : entry;
    }

    /// <summary>From now on every message of a later start goes there.</summary>
    /// <param name="take">Gets it on any thread. The other start waits until this is done.</param>
    /// <param name="log">Gets what went wrong.</param>
    public void Listen(Func<string, Task> take, Action<string> log) => _listening = Task.Run(() => InstancePipe.ListenAsync(_pipe, take, _patience, log, _stop.Token));

    public void Dispose()
    {
        _stop.Cancel();
        _listening.Wait(_patience);
        _stop.Dispose();
        if (_isOurs) _mutex.ReleaseMutex();
        _mutex.Dispose();
    }

    /// <summary>
    /// Tries until the message arrives or the other one is gone: it can be too busy for a moment, and it no longer listens
    /// while it ends. Whoever gives up too early opens a second window.
    /// </summary>
    private Entry Tell(string message)
    {
        // The mutex of 3.x cannot be seen on Linux and macOS, but it listens at the same pipe.
        if (_isOurs) return !OperatingSystem.IsWindows() && Send(message, Glance) ? Entry.Done : Entry.First;

        var clock = Stopwatch.StartNew();
        do
        {
            if (Send(message, Glance * 4)) return Entry.Done;
            if (TakeMutex(Glance)) return Entry.First;
        }
        while (clock.Elapsed < _patience);
        return Entry.NoAnswer;
    }

    private bool Send(string message, TimeSpan patience) => InstancePipe.SendAsync(_pipe, message, patience).GetAwaiter().GetResult();

    private bool TakeMutex(TimeSpan patience)
    {
        try
        {
            _isOurs = _isOurs || _mutex.WaitOne(patience);
        }
        catch (AbandonedMutexException)
        {
            // The other one has crashed or was killed, and now the mutex is ours.
            _isOurs = true;
        }

        return _isOurs;
    }
}
