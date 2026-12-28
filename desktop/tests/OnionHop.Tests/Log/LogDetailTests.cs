using System.Collections.Concurrent;
using FakeTor.Scripts;
using Microsoft.Extensions.Time.Testing;
using OnionHop.Core.Connecting;
using OnionHop.Core.Covering;
using OnionHop.Core.Engines;
using OnionHop.Core.Log;
using OnionHop.Core.Runtime;
using OnionHop.Core.TorControl;
using OnionHop.Tests.Engines;
using OnionHop.Tests.Fakes;
using OnionHop.Tunnel;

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

    /// <summary>Tor's own words, from a start with bridges on a real computer.</summary>
    [Theory]
    [InlineData("[notice] Bridge 'x' has both an IPv4 and an IPv6 address.  Will prefer using its IPv6 address ([2001:db8::7]:443) based on the configured Bridge address.")]
    [InlineData("[notice] new bridge descriptor 'x' (cached): $0123456789ABCDEF0123456789ABCDEF01234567~x at 192.0.2.7 and [2001:db8::7]")]
    [InlineData(@"[warn] Path for GeoIPv6File (..\tor\geoip6) is relative and will resolve to C:\Users\Jane Doe\OnionHop\tor\geoip6. Is this what you wanted?")]
    [InlineData(@"[warn] Path for DataDirectory (.) is relative and will resolve to C:\Users\Jane Doe\OnionHop\tor-data-4. Is this what you wanted?")]
    public void Lines_that_say_nothing_to_anybody_are_only_among_the_details(string line)
    {
        using var detail = new LogDetail(new FakeTimeProvider());
        var log = new List<string>();
        var output = new EngineOutput("Tor", "listens on ", new LineFilter(new EngineFolders("engines"), null, []), log.Add, detail);
        output.Take($"Oct 03 14:03:02.000 {line}");
        Assert.Empty(log);

        detail.Set(true);
        output.Take($"Oct 03 14:03:02.000 {line}");
        Assert.Single(log);

        // Or it would be given as the reason why Tor has ended.
        Assert.Empty(output.LastLines);
    }

    /// <summary>The tunnel sends addresses because it has asked Tor for the names itself, and the warning only made people afraid.</summary>
    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void The_warning_about_programs_that_only_know_an_address_is_not_for_the_tunnel(bool hasTunnel, bool isDetailed, bool isInTheLog)
    {
        const string warning = "Oct 03 14:03:02.000 [warn] Your application (using socks5 to port 443) is giving Tor only an IP address. Applications that do DNS resolves themselves may leak information.";
        using var detail = new LogDetail(new FakeTimeProvider());
        detail.Set(isDetailed);
        var log = new List<string>();
        var output = new EngineOutput("Tor", "listens on ", new LineFilter(new EngineFolders("engines"), null, []), log.Add, detail, () => hasTunnel);

        output.Take(warning);

        Assert.Equal(isInTheLog, log.Count == 1);

        // It is not why Tor has ended either.
        Assert.Equal(!hasTunnel, output.LastLines.Count == 1);
    }

    /// <summary>Somebody who opens one page makes dozens of the first kind, and then nobody finds the others.</summary>
    [Theory]
    [InlineData("+0100 2026-12-28 17:00:00 INFO [1234 0ms] inbound/tun[tun-in]: inbound connection to example.org:443", false)]
    [InlineData("INFO[0000] sing-box started (0.27s)", false)]
    [InlineData("+0100 2026-12-28 17:00:00 WARN network: no interface", true)]
    [InlineData("+0100 2026-12-28 17:00:00 ERROR [1234 5.0s] connection: open connection to example.org:443: INFO is missing", true)]
    [InlineData("FATAL[0000] start service: no adapter", true)]
    public async Task What_the_tunnel_program_says_about_each_connection_is_only_among_the_details(string line, bool isAlwaysThere)
    {
        Assert.Equal(isAlwaysThere ? [$"Tunnel program: {line}"] : [], await HeardAsync(isDetailed: false));
        Assert.Equal([$"Tunnel program: {line}"], await HeardAsync(isDetailed: true));

        async Task<string[]> HeardAsync(bool isDetailed)
        {
            using var detail = new LogDetail(new FakeTimeProvider());
            detail.Set(isDetailed);
            await using var host = new FakeTunnelHost(new CallLog());
            var parts = new TunnelParts(host, _ => [], _ => throw new InvalidOperationException(), (_, _, _) => Task.FromResult(TunnelCarrying.Yes), _ => null) { Detail = detail };
            var log = new ConcurrentQueue<string>();
            var keeper = new TunnelKeeper(parts, new EngineSlot(), _ => { }, _ => { }, log.Enqueue);
            host.Say(new HelperEvent.LogLine(HelperEvent.LogLine.OfTheProgram + line));
            await keeper.DisposeAsync();
            return [.. log];
        }
    }

    [Theory]
    [InlineData("[warn] Path for DataDirectory is not a folder")]
    [InlineData("[warn] Our clock is 3 hours behind the time published in the consensus network status document")]
    [InlineData("[notice] Bootstrapped 14% (handshake): Handshaking with a relay")]
    [InlineData("[warn] Proxy Client: unable to connect OR connection (handshaking (proxy)) with 192.0.2.7:443 (\"general SOCKS server failure\")")]
    public void Every_other_line_is_in_the_log(string line)
    {
        var log = new List<string>();
        new EngineOutput("Tor", "listens on ", new LineFilter(new EngineFolders("engines"), null, []), log.Add).Take(line);
        Assert.Single(log);
    }

    /// <summary>It answers and says with an event what it has heard.</summary>
    private static ScriptedAnswer Hears(string level) => new(
        $"SETCONF Log=\"{level} stdout\"", $"250 OK\r\n650 STATUS_CLIENT WARN BOOTSTRAP PROGRESS=100 TAG=done SUMMARY=\"x\" WARNING=\"heard {level}\" REASON=CLOCK_SKEW\r\n");

    private static async Task<string?> WhatTorHasHeardAsync(ITorSession session) => (await EngineBench.ReachesAsync(session, 100, withProblem: true)).Problem?.Detail;
}
