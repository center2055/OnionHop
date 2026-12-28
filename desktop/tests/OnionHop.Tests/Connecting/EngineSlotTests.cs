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
}
