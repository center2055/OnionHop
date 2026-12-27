using OnionHop.App.Shell;
using OnionHop.App.Start;
using OnionHop.Core.Connecting;
using OnionHop.Core.Relays;
using OnionHop.Core.Storage;

namespace OnionHop.App.Relays;

/// <summary>
/// Gets the list of relays from the running Tor, once for each connection and when somebody wants to see it. Nobody else is
/// ever asked. It is kept, so that a relay can also be chosen while there is no connection.
/// </summary>
/// <param name="store">The last list.</param>
/// <param name="connection">Has the running Tor.</param>
/// <param name="time">For its age.</param>
internal sealed class RelayWatch(Store<RelayList> store, IConnection connection, TimeProvider time) : IDisposable
{
    /// <summary>The network agrees on a new one every hour.</summary>
    private static readonly TimeSpan UntilOld = TimeSpan.FromHours(1);

    private readonly CancellationTokenSource _over = new();
    private DateTimeOffset? _since;
    private DateTimeOffset _askedAt;

    /// <summary>On the thread of the window.</summary>
    public event Action? Changed;

    public RelayList List => store.Current;

    /// <summary>The Tor that runs now has told this list.</summary>
    public bool IsFromNow { get; private set; }

    public bool IsAsking { get; private set; }

    /// <summary>The last question got no answer.</summary>
    public bool HasFailed { get; private set; }

    public void Follow(SnapshotSource source)
    {
        source.Changed += Take;
        Take(source.Current);
    }

    /// <summary>For somebody who opens the page: a connection can stand for weeks.</summary>
    public Task FreshenAsync() => _since is not null && !(IsFromNow && time.GetUtcNow() - _askedAt < UntilOld) ? AskAsync() : Task.CompletedTask;

    /// <summary>A question without an answer changes nothing about the list, and never makes an old one new (3.11).</summary>
    public async Task AskAsync()
    {
        if (IsAsking || _since is null) return;
        IsAsking = true;
        Changed?.Invoke();
        try
        {
            // While Tor answers it can end, and the next one can already be there.
            for (DateTimeOffset? asked = null; _since is { } since && since != asked; asked = since)
            {
                var list = await connection.ReadRelaysAsync(_over.Token);
                if (list is not null) store.Update(_ => list);
                if (_since == since) (IsFromNow, HasFailed, _askedAt) = (IsFromNow || list is not null, list is null, time.GetUtcNow());
            }
        }
        catch (Exception error) when (error is OperationCanceledException or ObjectDisposedException)
        {
            // The program ends.
        }

        IsAsking = false;
        Changed?.Invoke();
    }

    public void Dispose() => _over.Cancel();

    private void Take(Snapshot now)
    {
        var since = (now.State as ConnectionState.Connected)?.Since;
        if (since == _since) return;
        (_since, IsFromNow, HasFailed) = (since, false, false);
        if (since is null) Changed?.Invoke();
        else _ = AskAsync();
    }
}
