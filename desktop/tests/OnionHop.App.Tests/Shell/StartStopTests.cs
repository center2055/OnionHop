using OnionHop.App.Shell;
using OnionHop.App.Tests.Start;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;

namespace OnionHop.App.Tests.Shell;

public sealed class StartStopTests : IAsyncDisposable
{
    private readonly FakeConnection _connection = new();
    private readonly StartStop _startStop;
    private Snapshot _seen = Snapshots.Off;
    private ReasonException? _problem;

    public StartStopTests() => _startStop = new StartStop(() => _seen, Request, _connection.ConnectAsync, _connection.DisconnectAsync, now => _seen = now);

    public ValueTask DisposeAsync() => _connection.DisposeAsync();

    [Fact]
    public async Task The_word_decides_what_a_press_does()
    {
        await _startStop.PressAsync(connects: true);
        _seen = Snapshots.Connected;
        await _startStop.PressAsync(connects: false);

        Assert.Equal(["connect", "disconnect"], _connection.Calls);
    }

    /// <summary>The word changes while the finger comes down: whoever wanted to connect must not disconnect.</summary>
    [Fact]
    public async Task A_press_on_a_word_that_is_gone_does_nothing()
    {
        await _startStop.PressAsync(connects: false);
        _seen = Snapshots.Connecting;
        await _startStop.PressAsync(connects: true);
        _seen = Snapshots.Disconnecting;
        await _startStop.PressAsync(connects: false);

        Assert.Empty(_connection.Calls);
    }

    [Fact]
    public async Task Settings_that_cannot_work_are_told_and_not_tried()
    {
        _problem = new ReasonException(new Reason(ReasonCode.OwnBridgesInvalid));

        await _startStop.PressAsync(connects: true);

        Assert.Empty(_connection.Calls);
        Assert.Equal(ReasonCode.OwnBridgesInvalid, Assert.IsType<ConnectionState.Failed>(_seen.State).Report.Main.Code);
    }

    private ConnectionRequest Request() => _problem is null ? RequestFrom.Settings(Look.Stage.Settings(), OwnBridges.Empty, () => []).Request : throw _problem;
}
