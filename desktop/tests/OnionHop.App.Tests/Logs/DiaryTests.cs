using OnionHop.App.Logs;
using OnionHop.App.Tests.Home;
using OnionHop.Core.Connecting;
using OnionHop.Tunnel;

namespace OnionHop.App.Tests.Logs;

/// <summary>What the log says about the connection.</summary>
public sealed class DiaryTests
{
    [Fact]
    public void A_connection_is_told_from_the_first_try_to_the_end()
    {
        var first = Homes.Try(Way.Direct, AttemptResult.Running, 0) with { Number = 1, Elapsed = TimeSpan.Zero };
        var second = Homes.Try(Homes.Snowflake, AttemptResult.Running, 0) with { Number = 2, Elapsed = TimeSpan.Zero, BridgesOffered = 2 };
        var failed = first with { Result = AttemptResult.Failed, Elapsed = TimeSpan.FromSeconds(30), Reason = new Reason(ReasonCode.NothingAnswered) };
        Snapshot[] states =
        [
            Snapshot.Off,
            Homes.In(new ConnectionState.Connecting(first, 5)) with { Attempts = [first] },
            Homes.In(new ConnectionState.Connecting(first with { Percent = 5 }, 5)) with { Attempts = [first with { Percent = 5 }] },
            Homes.In(new ConnectionState.Connecting(second, 5)) with { Attempts = [failed, second] },
            Homes.In(new ConnectionState.Checking(second)) with { Attempts = [failed, second], Ports = new LocalPorts(9050, 9080, []) },
            Homes.Connected() with { Attempts = [failed, second with { Result = AttemptResult.Works, Percent = 100, Elapsed = TimeSpan.FromSeconds(12) }] },
            Snapshot.Off,
        ];

        Assert.Equal(
            [
                "Try 1, without a bridge",
                "Warning: Try 1, without a bridge: no answer after 30 seconds, NothingAnswered",
                "Try 2, Snowflake: 2 bridges",
                "Tor listens at 127.0.0.1:9050 and for HTTP at 127.0.0.1:9080",
                "Tor is ready. Checking whether a website answers through it",
                "Try 2, Snowflake: works after 12 seconds",
                "The system proxy is on",
                "Connected",
                "The system proxy is off",
                "Disconnected",
            ],
            states.Zip(states.Skip(1), Diary.News).SelectMany(lines => lines));
    }

    /// <summary>The list of the tries begins again, and the first of them is not the first of the last time.</summary>
    [Fact]
    public void The_tries_of_the_next_connection_are_told_too()
    {
        var old = Homes.Try(Way.Direct, AttemptResult.Works, 100);
        var next = old with { StartedAt = Homes.Noon.AddHours(1), Result = AttemptResult.Running };
        Assert.Contains("Try 1, without a bridge", Diary.News(Snapshot.Off with { Attempts = [old] }, Snapshot.Off with { Attempts = [next] }));
    }

    [Fact]
    public void What_protects_less_than_it_should_is_a_warning()
    {
        var before = Homes.Connected(new Coverage.WholeComputer([]));
        Assert.Equal(["Warning: Nothing goes through the tunnel"], Diary.News(before, before with { Tunnel = TunnelCarrying.No }));
        Assert.Equal(["Warning: Another program has changed the system proxy, so what uses it does not go through Tor"], Diary.News(before, before with { Notices = ConnectionNotices.SystemProxyTakenAway }));
        Assert.Equal(["Warning: The connection was lost: EngineStopped"], Diary.News(before, before with { State = new ConnectionState.Reconnecting(new Reason(ReasonCode.EngineStopped), Homes.Try(Way.Direct, AttemptResult.Running, 0), null) }));
        Assert.Equal(["Error: Could not connect: NothingAnswered"], Diary.News(before, before with { State = new ConnectionState.Failed(FailureReport.Of(new Reason(ReasonCode.NothingAnswered))) }));
    }

    /// <summary>Those of the tunnel were once all called a hole in the block, and one of them comes with nearly every tunnel.</summary>
    [Fact]
    public void Every_notice_is_told_in_its_own_words()
    {
        var before = Homes.Connected(new Coverage.WholeComputer([]));
        var told = Enum.GetValues<ConnectionNotices>().Except([ConnectionNotices.None, ConnectionNotices.BlockWasDamaged])
            .ToDictionary(notice => notice, notice => Assert.Single(Diary.News(before, before with { Notices = notice })));

        Assert.Equal([ConnectionNotices.BlockDamaged], told.Where(line => line.Value.Contains("block", StringComparison.Ordinal)).Select(line => line.Key));
        Assert.All(told, line => Assert.DoesNotContain($"{line.Key}", line.Value, StringComparison.Ordinal));
        Assert.Distinct(told.Values);
    }

    /// <summary>Whoever reads it later sees when there was a hole, and that the block was not off meanwhile.</summary>
    [Fact]
    public void The_block_is_told_from_its_start_over_a_hole_to_its_end()
    {
        var open = Homes.Connected(new Coverage.WholeComputer([]));
        var hole = open with { Notices = ConnectionNotices.BlockDamaged | ConnectionNotices.BlockWasDamaged };
        var mended = open with { TrafficBlocked = true, Notices = ConnectionNotices.BlockWasDamaged };
        Snapshot[] states = [open, open with { TrafficBlocked = true }, hole, mended, open, open with { TrafficBlocked = true, BlocksOnlyApps = true }];

        Assert.Equal(
            [
                "The block is on: nothing gets past the tunnel",
                "Warning: A part of the block is missing, so something can get out past Tor",
                "The block is on: nothing gets past the tunnel",
                "The block is off",
                "The block is on: the chosen apps do not get past the tunnel",
            ],
            states.Zip(states.Skip(1), Diary.News).SelectMany(lines => lines));
    }

    [Fact]
    public void Tor_only_mode_is_told_too()
    {
        var states = new[] { TorOnlyState.Off, TorOnlyState.On, TorOnlyState.On, TorOnlyState.Damaged, TorOnlyState.Off }.Select(state => Snapshot.Off with { TorOnly = state }).ToList();

        Assert.Equal(
            [
                "Tor-only mode is on: the Windows firewall lets only Tor out",
                "Warning: Tor-only mode is on, but the Windows firewall lets other programs out",
                "Tor-only mode is off",
            ],
            states.Zip(states.Skip(1), Diary.News).SelectMany(lines => lines));
    }

    /// <summary>People post the log in public. Where somebody seems to be is known by nobody but them.</summary>
    [Fact]
    public void No_relay_no_address_and_no_country_is_named()
    {
        var told = string.Join('\n', Diary.News(Snapshot.Off, Homes.Connected(isDirect: true)));
        foreach (var secret in new[] { "192.0.2.44", "kestrel", "tulip", "bear", "AT", "NL", "DE" }) Assert.DoesNotContain(secret, told, StringComparison.Ordinal);
    }
}
