using System.Collections.Immutable;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Planning;
using OnionHop.Tests.Bridges;
using OnionHop.Tests.FakeTorTests;
using OnionHop.Tests.Planning;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Connecting;

/// <summary>What happens in which order from the click to "Connected".</summary>
public sealed class ConnectionOrderTests
{
    [Fact]
    public async Task Without_the_block_the_tunnel_comes_after_the_first_real_data()
    {
        await using var bench = new ConnectionBench();
        var shot = await bench.ConnectedAsync(ConnectionBench.Whole);

        Assert.Equal(["Preparing", "NeedsPermission", "Preparing", "Connecting", "Checking", "Connected"], bench.States);
        Assert.Equal(["ask for rights", "start Tor", "check traffic", "start tunnel", "Tor is ready", "check tunnel", "stop search for a proxy"], bench.Calls.All);
        Assert.Equal((TunnelCarrying.Yes, false), (shot.Tunnel, shot.TrafficBlocked));
        await bench.RunUntilAsync(_ => !bench.Proxy.Searches, step: 0);

        await bench.DisconnectAsync();
        Assert.Equal(["restore proxy", "proxy is as before", "stop tunnel", "stop Tor", "Tor is gone"], bench.Calls.All[^5..]);
        Assert.True(bench.Proxy.Searches);
    }

    /// <summary>Otherwise everything would go out past Tor until the first try works, which is what the block is there against.</summary>
    [Fact]
    public async Task With_the_block_the_tunnel_stands_before_anything_asks_the_internet()
    {
        await using var bench = new ConnectionBench();
        var shot = await bench.ConnectedAsync(ConnectionBench.Bridges(BridgePolicy.Always, "RU") with { Coverage = new Coverage.WholeComputer([]), Block = true });

        Assert.Equal(
            ["ask for rights", "start tunnel with block", "test bridges", "start Tor", "check traffic", "Tor is ready", "check tunnel", "stop search for a proxy"],
            bench.Calls.All);
        Assert.Equal((TunnelCarrying.Yes, true), (shot.Tunnel, shot.TrafficBlocked));
        Assert.Contains(bench.Shown, before => before is { State: ConnectionState.Connecting, TrafficBlocked: true });
    }

    /// <summary>The two wait for each other's port and data, so nothing at all is done.</summary>
    [Fact]
    public async Task An_open_OnionHop_3_comes_before_everything_else()
    {
        await using var bench = new ConnectionBench { IsOldVersionOpen = true };
        var hasPrepared = false;
        bench.OnFiles = _ => Task.FromResult(hasPrepared = true);

        Assert.Equal(ReasonCode.OldVersionRunning, (await bench.FailedAsync(ConnectionBench.Blocked)).Code);
        Assert.False(hasPrepared);
        Assert.Empty(bench.Calls.All);
    }

    [Fact]
    public async Task The_files_are_looked_at_at_every_connect_and_given_back_at_the_end()
    {
        await using var bench = new ConnectionBench();
        var looks = 0;
        bench.OnFiles = _ => Task.FromResult(++looks);
        for (var connects = 1; connects <= 2; connects++)
        {
            await bench.ConnectedAsync();
            Assert.Equal((connects, true), (looks, bench.AreFilesInUse));
            await bench.DisconnectAsync();
            Assert.False(bench.AreFilesInUse);
        }
    }

    /// <summary>A program finds a closed door then, and not one behind which nothing answers.</summary>
    [Fact]
    public async Task Our_ports_are_closed_before_Tor_ends()
    {
        await using var bench = new ConnectionBench();
        var (port, wasClosed) = (0, false);
        bench.Engine.OnStop = async () =>
        {
            await FakeTorLab.UntilFreeAsync(port);
            wasClosed = true;
        };
        port = (await bench.ConnectedAsync()).Ports!.Http!.Value;

        await bench.DisconnectAsync();
        Assert.True(wasClosed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Only_my_browser_and_the_bare_ports_never_ask_for_rights(bool onlyPorts) // (#84)
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync((onlyPorts ? ConnectionBench.OnlyPorts : ConnectionBench.Request) with { Block = true });
        await bench.DisconnectAsync();

        string[] tor = ["start Tor", "check traffic"], undone = ["stop Tor", "Tor is gone"];
        Assert.Equal(onlyPorts ? [.. tor, .. undone] : [.. tor, "set proxy to 9050", "restore proxy", "proxy is as before", .. undone], bench.Calls.All);
        Assert.DoesNotContain("NeedsPermission", bench.States);
        Assert.False(bench.Service.Current.TrafficBlocked);
    }

    [Theory]
    [InlineData(BridgePolicy.Automatic, "DE", false)]
    [InlineData(BridgePolicy.Automatic, "RU", true)]
    [InlineData(BridgePolicy.Always, "RU", true)]
    [InlineData(BridgePolicy.Never, "RU", false)]
    public async Task The_bridges_are_tested_first_only_where_that_pays_off(BridgePolicy policy, string country, bool isTested)
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(ConnectionBench.Bridges(policy, country));

        Assert.Equal(isTested, bench.Calls.All[0] == "test bridges");
        Assert.Equal(isTested, bench.Shown.Any(shot => shot.State is ConnectionState.Preparing { Step: PrepareStep.Bridges }));
    }

    [Fact]
    public async Task What_answered_the_test_is_tried_first_and_what_was_silent_last()
    {
        await using var bench = new ConnectionBench();
        var answered = PlanningSamples.Known.Where(line => line.Transport == Transport.WebTunnel).Skip(5).Take(2).ToImmutableArray();
        bench.OnTest = (_, _) => Task.FromResult(new BridgeTestResult(answered, ImmutableHashSet.Create(Transport.Snowflake), ImmutableHashSet<string>.Empty));
        await bench.ConnectedAsync(ConnectionBench.Bridges(BridgePolicy.Always, "RU"));

        Assert.Equal(answered.ToHashSet(), bench.Engine.Starts[0].Bridges.Take(2).ToHashSet());
        Assert.Equal(2, bench.Service.Current.Attempts[0].BridgesAnswered);
    }

    [Fact]
    public async Task A_test_that_breaks_or_hangs_only_costs_the_better_order() // (#81)
    {
        await using var bench = new ConnectionBench();
        bench.OnTest = (_, _) => throw new IOException("in use");
        await bench.ConnectedAsync(ConnectionBench.Bridges(BridgePolicy.Always, "RU"));
        await bench.DisconnectAsync();

        var testing = new TaskCompletionSource();
        bench.OnTest = async (_, cancel) =>
        {
            testing.SetResult();
            await ConnectionBench.HangAsync(cancel);
            return BridgeTestResult.None;
        };
        await bench.ConnectAsync(ConnectionBench.Bridges(BridgePolicy.Always, "RU"));
        await testing.Task.InTimeAsync();
        bench.Time.Advance(TimeSpan.FromMinutes(1));

        await bench.UntilAsync<ConnectionState.Connected>();
    }

    /// <summary>The bridge programs ask for these names past the tunnel. A name that is missing there leads them in a circle.</summary>
    [Fact]
    public async Task The_plan_of_the_tunnel_knows_the_names_of_all_bridges_that_can_get_a_try()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(ConnectionBench.Bridges(BridgePolicy.Always, "RU") with { Coverage = new Coverage.SomeApps([]), Block = true });

        var needs = Assert.Single(bench.TunnelNeeds);
        var names = PlanningSamples.Known.Where(line => line.Transport is Transport.Snowflake or Transport.WebTunnel or Transport.Obfs4).SelectMany(line => line.NamesToLookUp());
        Assert.Equal(names.Distinct().Order(), needs.EngineNames.Order());
        Assert.True(needs.WithSnowflake);
    }

    /// <summary>Of a long list each line only gets some, and the next try others.</summary>
    [Fact]
    public async Task The_plan_of_the_tunnel_knows_all_fronts_of_the_user_and_never_more_names_than_it_may_have()
    {
        await using var bench = new ConnectionBench();
        ImmutableArray<string> fronts = [.. Enumerable.Range(1, 60).Select(number => $"front{number}.example")];
        var request = ConnectionBench.Bridges(BridgePolicy.OnlyKind, kind: Transport.Snowflake) with { Coverage = ConnectionBench.Whole.Coverage, Block = true };
        await bench.ConnectedAsync(request with { Bridges = request.Bridges with { Fronts = fronts } });

        Assert.Empty(fronts.Except(Assert.Single(bench.TunnelNeeds).EngineNames));
        await bench.DisconnectAsync();

        bench.Known = [.. Enumerable.Range(1, 300).Select(number => Sample.Line(Sample.WebTunnel(number)))];
        await bench.ConnectedAsync(request with { Bridges = request.Bridges with { Kind = Transport.WebTunnel } });

        Assert.Equal(PlanCheck.MaxEntries, bench.TunnelNeeds.Last().EngineNames.Length);
    }

    /// <summary>A network that calls itself "site.example" would otherwise hear of everybody who looks for www.site.example.</summary>
    [Fact]
    public async Task Of_the_endings_that_a_network_names_only_the_known_ones_stay_past_Tor_and_none_if_it_is_closed()
    {
        await using var bench = new ConnectionBench();
        bench.Network.SearchDomains = ["site.example", "fritz.box"];
        var request = ConnectionBench.Whole with { AllowHomeNetwork = true, Expert = ConnectionBench.Whole.Expert with { OwnEndings = ["corp.example"] } };
        await bench.ConnectedAsync(request);
        Assert.Equal(["corp.example", "fritz.box"], Assert.Single(bench.Helper.Plans).Names.HomeSuffixes);

        Assert.Null(await bench.ApplyAsync(request with { AllowHomeNetwork = false }));
        await bench.UntilAsync(_ => bench.Helper.Plans.Count == 2);
        Assert.Empty(bench.Helper.Plans[^1].Names.HomeSuffixes);
    }

    /// <summary>For a name that it was not told the tunnel asks Tor, and Tor waits for just this bridge.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Bridges_from_newer_lists_get_a_try_only_if_the_tunnel_can_know_their_names(bool isTunnel)
    {
        await using var bench = new ConnectionBench();
        var request = ConnectionBench.Bridges(BridgePolicy.OnlyKind, kind: Transport.WebTunnel);
        await bench.ConnectedAsync(isTunnel ? request with { Coverage = ConnectionBench.Whole.Coverage } : request);
        var older = bench.Known;
        bench.Known = [.. Enumerable.Range(100, 12).Select(number => Sample.Line(Sample.WebTunnel(number)))];

        bench.Engine.Session.Exit(ReasonCode.EngineStopped);
        await bench.UntilConnectedAsync(2);
        Assert.Empty(bench.Engine.Starts[^1].Bridges.Except(isTunnel ? older : bench.Known));
        if (!isTunnel) return;

        // A new plan tells the tunnel all names, so there the newer ones may come.
        Assert.Null(await bench.ApplyAsync(request with { Coverage = ConnectionBench.Whole.Coverage, AllowHomeNetwork = !request.AllowHomeNetwork, Engine = TorEngineKind.ArtiHop }));
        await bench.UntilConnectedAsync(3);
        Assert.Empty(bench.Engine.Starts[^1].Bridges.Except(bench.Known));
        Assert.Empty(bench.Engine.Starts[^1].Bridges.SelectMany(line => line.NamesToLookUp()).Except(bench.TunnelNeeds.Last().EngineNames));
    }

    [Fact]
    public async Task The_engine_starts_with_exactly_what_the_user_has_chosen()
    {
        await using var bench = new ConnectionBench();
        var request = ConnectionBench.OnlyPorts with
        {
            Engine = TorEngineKind.ArtiHop,
            Route = new RouteChoice(new RelayPin.Country("ch"), new RelayPin.Country("nl")),
            Share = new LanShare(System.Net.IPAddress.Parse("192.168.1.20")),
            UpstreamProxy = new UpstreamProxy(UpstreamProxyKind.Socks5, "proxy.example", 1080, null, null),
        };
        bench.Cards = [];
        Assert.Equal(ReasonCode.ShareAddressGone, (await bench.FailedAsync(request)).Code); // (#89)

        // On all addresses every program of this computer can be reached, so this test opens no such port.
        request = request with { Share = null };
        await bench.ConnectedAsync(request);

        var start = Assert.Single(bench.Engine.Starts);
        Assert.Equal((request.Route, request.UpstreamProxy, request.Expert.Tor, 9050), (start.Route, start.UpstreamProxy, start.Options, start.SocksPort));
        Assert.Equal([TorEngineKind.ArtiHop], bench.EngineKinds);
    }
}
