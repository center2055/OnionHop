using Microsoft.Extensions.Time.Testing;
using OnionHop.Core.Connecting;
using OnionHop.Core.Engines;
using OnionHop.Tests.Fakes;

namespace OnionHop.Tests.Connecting;

public sealed class EngineSlotTests
{
    private static readonly EngineStart Start = new(9050, [], ConnectionBench.Request.Route, UpstreamProxy: null, Share: null, ConnectionBench.Request.Expert.Tor);

    private readonly CallLog _calls = new();
    private readonly FakeTorEngine _engine;
    private readonly EngineSlot _slot = new();

    public EngineSlotTests() => _engine = new FakeTorEngine(_calls);

    [Fact]
    public async Task The_last_engine_is_gone_before_the_next_one_starts()
    {
        await _slot.StartAsync(_engine, Start, TestContext.Current.CancellationToken);
        await _slot.StartAsync(_engine, Start, TestContext.Current.CancellationToken);

        Assert.Equal(["start Tor", "stop Tor", "Tor is gone", "start Tor"], _calls.All);
    }

    /// <summary>The tunnel can go away again just then, and Tor must not run on without it.</summary>
    [Theory]
    [InlineData(false, "let Tor go on")]
    [InlineData(true, "pause Tor")]
    public async Task A_push_does_not_end_a_pause_that_begins_meanwhile(bool isPaused, string last)
    {
        var time = new FakeTimeProvider();
        await _slot.StartAsync(_engine, Start, TestContext.Current.CancellationToken);
        var push = _slot.PushAsync(time, TestContext.Current.CancellationToken);
        if (isPaused) await _slot.PauseAsync();

        time.Advance(TimeSpan.FromSeconds(1));
        await push.InTimeAsync();

        Assert.Equal(last, _calls.All[^1]);
    }

    /// <summary>
    /// The tunnel can come back in the moment in which a Tor that has just started is paused. If the word to go on is there
    /// before the word to pause, Tor would stay paused beside a tunnel that stands.
    /// </summary>
    [Fact]
    public async Task A_start_during_a_pause_that_ends_meanwhile_leaves_Tor_running()
    {
        await _slot.PauseAsync();
        _engine.Script = session => session.OnQuestion = _ => _calls.All.Count(call => call == "pause Tor") == 1 && !_calls.All.Contains("let Tor go on") ? _slot.GoOnAsync() : Task.CompletedTask;

        await _slot.StartAsync(_engine, Start, TestContext.Current.CancellationToken).InTimeAsync();

        Assert.Equal(["start Tor", "pause Tor", "let Tor go on", "let Tor go on"], _calls.All);
    }

    /// <summary>The other way round: the tunnel goes away while the word to go on is on its way.</summary>
    [Fact]
    public async Task A_push_that_ends_when_the_tunnel_goes_away_leaves_Tor_paused()
    {
        var time = new FakeTimeProvider();
        _engine.Script = session => session.OnQuestion = _ => _calls.All[^1] == "let Tor go on" ? _slot.PauseAsync() : Task.CompletedTask;
        await _slot.StartAsync(_engine, Start, TestContext.Current.CancellationToken);
        var push = _slot.PushAsync(time, TestContext.Current.CancellationToken);

        time.Advance(TimeSpan.FromSeconds(1));
        await push.InTimeAsync();

        Assert.Equal(["start Tor", "pause Tor", "let Tor go on", "pause Tor", "pause Tor"], _calls.All);
    }
}
