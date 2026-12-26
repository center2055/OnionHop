using OnionHop.App.Start;
using OnionHop.Core.Connecting;

namespace OnionHop.App.Tests.Start;

/// <summary>Connects to nothing. The test says which state comes next.</summary>
internal sealed class FakeConnection : IConnection
{
    public event Action<Snapshot>? Changed;

    public Snapshot Current { get; private set; } = Snapshot.Off;

    /// <summary>What was asked for, in the order in which it came.</summary>
    public List<string> Calls { get; } = [];

    public ConnectionRequest? Request { get; private set; }

    /// <summary>How long it takes until everything is undone.</summary>
    public Task Undoing { get; set; } = Task.CompletedTask;

    public void Tell(ConnectionState state) => Tell(Current with { State = state });

    public void Tell(Snapshot snapshot)
    {
        Current = snapshot with { Version = Current.Version + 1 };
        Changed?.Invoke(Current);
    }

    public Task ConnectAsync(ConnectionRequest request)
    {
        Calls.Add("connect");
        Request = request;
        return Task.CompletedTask;
    }

    public Task DisconnectAsync()
    {
        Calls.Add("disconnect");
        return Undoing;
    }

    public Task CleanUpAsync()
    {
        Calls.Add("clean up");
        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        Calls.Add("undo");
        await Undoing;
        Calls.Add("undone");
    }
}
