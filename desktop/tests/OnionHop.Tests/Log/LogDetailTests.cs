using FakeTor.Scripts;
using Microsoft.Extensions.Time.Testing;
using OnionHop.Core.Engines;
using OnionHop.Core.Log;
using OnionHop.Core.Runtime;
using OnionHop.Core.TorControl;
using OnionHop.Tests.Engines;

namespace OnionHop.Tests.Log;

/// <summary>"Detailed for 10 minutes" on the page Logs.</summary>
public sealed class LogDetailTests : SessionTests
{
    [Fact]
    public void The_details_end_by_themselves_after_ten_minutes()
    {
        var time = new FakeTimeProvider();
        using var detail = new LogDetail(time);
        var changes = new List<bool>();
        detail.Changed += () => changes.Add(detail.Until is not null);

        detail.Set(true);
        time.Advance(TimeSpan.FromMinutes(9));
        detail.Set(true);
        Assert.Equal([true], changes);
        time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal([true, false], changes);

        // Whoever ends them earlier and begins again has the whole time again.
        detail.Set(true);
        time.Advance(TimeSpan.FromMinutes(5));
        detail.Set(false);
        detail.Set(true);
        time.Advance(TimeSpan.FromMinutes(9));
        Assert.NotNull(detail.Until);
        time.Advance(TimeSpan.FromMinutes(1));
        Assert.Null(detail.Until);
    }

    [Fact]
    public async Task A_running_Tor_is_told_to_say_more_and_then_less_again()
    {
        var session = await Bench.ConnectedAsync(Good.With(Hears("info"), Hears("notice")));
        Bench.Detail.Set(true);
        Assert.Equal("heard info", await WhatTorHasHeardAsync(session));
        Bench.Detail.Set(false);
        Assert.Equal("heard notice", await WhatTorHasHeardAsync(session));
    }

    /// <summary>The next try is another Tor.</summary>
    [Fact]
    public async Task A_Tor_that_starts_in_these_ten_minutes_says_more_from_the_beginning()
    {
        Bench.Detail.Set(true);
        var session = await Bench.StartAsync(Good.With(Hears("info")));
        Assert.Equal("heard info", await WhatTorHasHeardAsync(session));
    }

    /// <summary>The page Home and a failure name the last lines, and there are hundreds of these.</summary>
    [Fact]
    public void The_details_are_in_the_log_and_not_among_the_last_words_of_Tor()
    {
        var log = new List<string>();
        var output = new EngineOutput("Tor", "listens on ", new LineFilter(new EngineFolders("engines"), null, []), log.Add);
        output.Take("Oct 03 14:03:02.000 [warn] The reason");
        for (var i = 0; i < 100; i++) output.Take($"Oct 03 14:03:02.000 [info] Detail {i}");
        output.Take("[debug] Detail without a time");

        Assert.Equal(["Oct 03 14:03:02.000 [warn] The reason"], output.LastLines);
        Assert.Equal(102, log.Count);
        Assert.True(output.Lines.TryRead(out _));
        Assert.False(output.Lines.TryRead(out _));
    }

    /// <summary>It answers and says with an event what it has heard.</summary>
    private static ScriptedAnswer Hears(string level) => new(
        $"SETCONF Log=\"{level} stdout\"", $"250 OK\r\n650 STATUS_CLIENT WARN BOOTSTRAP PROGRESS=100 TAG=done SUMMARY=\"x\" WARNING=\"heard {level}\" REASON=CLOCK_SKEW\r\n");

    private static async Task<string?> WhatTorHasHeardAsync(ITorSession session) => (await EngineBench.ReachesAsync(session, 100, withProblem: true)).Problem?.Detail;
}
