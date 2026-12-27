using System.Collections.Immutable;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Tests.Bridges;

namespace OnionHop.Tests.Connecting;

/// <summary>What Tor's bridge service gave this user for his country. Few others have these, so they are blocked last.</summary>
public sealed class BridgesFromTorTests
{
    private static readonly ConnectionRequest InIran = ConnectionBench.Bridges(BridgePolicy.OnlyKind, "IR", Transport.WebTunnel);

    [Theory]
    [InlineData("IR", true)]
    [InlineData("CN", false)]
    public async Task They_lead_in_the_country_they_are_for(string country, bool lead)
    {
        var given = Bridges(first: 500, 2);
        await using var bench = Bench(given);
        await bench.ConnectedAsync(ConnectionBench.Bridges(BridgePolicy.OnlyKind, country, Transport.WebTunnel));

        var used = Assert.Single(bench.Engine.Starts).Bridges;
        Assert.Equal(lead, used.Take(2).SequenceEqual(given));
        Assert.Equal(lead ? 2 : 0, used.Count(given.Contains));
        Assert.Equal(lead ? BridgeOrigin.TorForCountry : BridgeOrigin.Known, ((ConnectionState.Connected)bench.Service.Current.State).Way.Origin);
    }

    /// <summary>They are often in the public lists too, and a bridge through which no page came gets no second try.</summary>
    [Fact]
    public async Task Each_of_them_gets_only_one_try()
    {
        var given = Bridges(first: 500, 2);
        await using var bench = Bench(given);
        bench.Known = [.. bench.Known, .. given];
        bench.OnCheck = _ => Task.FromResult<Reason?>(new Reason(ReasonCode.NoTraffic));

        await bench.FailedAsync(InIran);

        var used = bench.Engine.Starts.SelectMany(start => start.Bridges).ToList();
        Assert.Equal(3, bench.Engine.Starts.Count);
        Assert.Equal(given, used.Where(given.Contains));
        Assert.Equal(used.Count, used.Distinct().Count());
    }

    /// <summary>A tunnel that stands knows only the names it was told. For another one it would ask Tor, which waits for this bridge.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task New_ones_wait_until_the_tunnel_can_know_their_names(bool isTunnel)
    {
        var given = Bridges(first: 500, 2);
        await using var bench = Bench(given);
        await bench.ConnectedAsync(isTunnel ? InIran with { Coverage = ConnectionBench.Whole.Coverage } : InIran);
        if (isTunnel) Assert.Empty(given.SelectMany(line => line.NamesToLookUp()).Except(Assert.Single(bench.TunnelNeeds).EngineNames));
        var newer = Bridges(first: 700, 2);
        bench.FromTor = _ => newer;

        bench.Engine.Session.Exit(ReasonCode.EngineStopped);
        await bench.UntilConnectedAsync(2);

        Assert.Equal(isTunnel ? given : newer, bench.Engine.Starts[^1].Bridges.Take(2));
    }

    private static ConnectionBench Bench(ImmutableArray<BridgeLine> given) => new()
    {
        Known = Bridges(first: 1, 90),
        FromTor = country => country == "IR" ? given : [],
    };

    private static ImmutableArray<BridgeLine> Bridges(int first, int count) =>
        [.. Enumerable.Range(first, count).Select(number => Sample.Line(Sample.WebTunnel(number).Replace(Sample.Fingerprint, $"{number:D40}", StringComparison.Ordinal)))];
}
