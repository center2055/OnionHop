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
    private bool _isAsked;
    private bool? _wasOnlyBrowser;

    public StartStopTests() => _startStop = new StartStop(() => _seen, onlyBrowser => Request(onlyBrowser), _connection.ConnectAsync, _connection.DisconnectAsync, state => _seen = _seen with { State = state }, () => _isAsked);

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

    /// <summary>Such as the question whether to connect without the settings.</summary>
    [Fact]
    public async Task While_the_user_is_asked_something_nothing_connects_but_it_can_always_be_ended()
    {
        _isAsked = true;
        await _startStop.PressAsync(connects: true);
        Assert.Empty(_connection.Calls);

        _seen = Snapshots.Connected;
        await _startStop.PressAsync(connects: false);
        Assert.Equal(["disconnect"], _connection.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Whoever_presses_can_ask_for_the_browser_only(bool onlyBrowser)
    {
        await _startStop.PressAsync(connects: true, onlyBrowser);

        Assert.Equal((1, onlyBrowser), (_connection.Calls.Count, _wasOnlyBrowser));
    }

    private ConnectionRequest Request(bool onlyBrowser)
    {
        _wasOnlyBrowser = onlyBrowser;
        return Settled();
    }

    private ConnectionRequest Settled() => _problem is null ? RequestFrom.Settings(Look.Stage.Settings(), OwnBridges.Empty, () => []).Request : throw _problem;
}
