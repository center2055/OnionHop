using System.Collections.Immutable;
using System.Net;
using OnionHop.Core.Connecting;
using OnionHop.Core.Runtime;
using OnionHop.Tunnel;

namespace OnionHop.Core.Covering;

/// <summary>What stands in every plan and in no wish of the user.</summary>
/// <param name="EnginePaths">All programs of OnionHop that reach the internet past the tunnel.</param>
/// <param name="LoginOf">The login of one program at Tor's port. The same for the whole connection.</param>
/// <param name="Check">The site that OnionHop asks for.</param>
/// <param name="FakeAddressEpoch">Another one at every start.</param>
/// <param name="ListOf">The list that a rule for a country or a kind of websites needs. Null: it needs none, or it is not here.</param>
internal sealed record PlanFacts(ImmutableArray<string> EnginePaths, Func<AppMatcher, string> LoginOf, TunnelCheck Check, byte FakeAddressEpoch, Func<SiteRule, SiteList?> ListOf);

/// <summary>Turns what the user wants and what the network says into the plan of the tunnel. Asks nobody and changes nothing.</summary>
internal static class TunnelPlanner
{
    /// <summary>Reached through Tor and over HTTPS. Its certificate names this address.</summary>
    private static IPEndPoint DnsThroughTor => IPEndPoint.Parse("1.1.1.1:443");

    /// <summary>What the tunnel cannot do, known before anything starts. Null: it can be tried.</summary>
    /// <param name="request">What was asked for.</param>
    /// <param name="system">On which system.</param>
    /// <param name="canBlock">Whether there is a program here that can block the internet.</param>
    public static Reason? WhyNot(ConnectionRequest request, SystemKind system, bool canBlock)
    {
        // macOS follows in step 21.
        if (system == SystemKind.MacOS) return new Reason(ReasonCode.NotInThisVersion, "The tunnel on this system. Programs that use a proxy can go through Tor here");
        if (request.Block && !canBlock) return new Reason(ReasonCode.NoFirewallTool);
        if (AppsOf(request.Coverage).Length + request.Sites.Length > PlanCheck.MaxEntries) return new Reason(ReasonCode.TunnelStartFailed, $"There are more than {PlanCheck.MaxEntries} rules for programs and sites");
        return RunsIntoTunnel(request) ? new Reason(ReasonCode.UpstreamProxyInsideTunnel) : null;
    }

    /// <exception cref="ReasonException">The plan is outside the limits.</exception>
    public static RoutingPlan Plan(TunnelNeeds needs, PlanFacts facts)
    {
        var request = needs.Request;
        var (proxyAddress, proxyName) = AddressOf(request.UpstreamProxy);
        var plan = new RoutingPlan(
            Default: request.Coverage is Coverage.WholeComputer ? TrafficPath.Tor : TrafficPath.Direct,
            TorSocks: new IPEndPoint(IPAddress.Loopback, request.Expert.SocksPort),
            OnionProxyPort: null,
            Apps: [.. AppsOf(request.Coverage).Select(rule => new AppRoute(rule.App, rule.Path, rule.Path == TrafficPath.Tor ? facts.LoginOf(rule.App) : null))],
            Sites: WithLists(request.Sites, facts.ListOf),
            facts.EnginePaths,
            EngineUdp: needs.WithSnowflake,
            AlwaysDirect: proxyAddress is null ? [] : [proxyAddress],
            new NamePlan(DnsThroughTor, needs.EndingsAtHome, [.. ((string?[])[proxyName, .. needs.EngineNames]).OfType<string>().Distinct().Take(PlanCheck.MaxEntries)]),
            facts.Check,
            request.AllowHomeNetwork,
            facts.FakeAddressEpoch,
            request.Expert.Tunnel);
        return PlanCheck.Check(plan) is { } wrong ? throw new ReasonException(new Reason(ReasonCode.TunnelStartFailed, $"The plan is refused: {wrong}")) : plan;
    }

    /// <summary>A list that is missing, or that is too much with the others, is left out. Its rule then does nothing (#68).</summary>
    private static ImmutableArray<SiteRoute> WithLists(ImmutableArray<SiteRule> rules, Func<SiteRule, SiteList?> listOf)
    {
        var room = PlanCheck.MaxBytesOfAllLists;
        var sites = ImmutableArray.CreateBuilder<SiteRoute>(rules.Length);
        foreach (var rule in rules)
        {
            var list = listOf(rule);
            if (list?.Content.Length > room) list = null;
            room -= list?.Content.Length ?? 0;
            sites.Add(new SiteRoute(rule.Kind, rule.Value, rule.Path, list is null ? [] : [list]));
        }

        return sites.MoveToImmutable();
    }

    private static ImmutableArray<AppRule> AppsOf(Coverage coverage) => coverage switch
    {
        Coverage.SomeApps some => some.Apps,
        Coverage.WholeComputer whole => whole.Apps,
        _ => [],
    };

    /// <summary>
    /// A proxy on this computer reaches the internet as a program of its own. Only one that goes out directly does not end in
    /// the Tor that waits for it (#80). Which program it is only the user knows.
    /// </summary>
    private static bool RunsIntoTunnel(ConnectionRequest request) =>
        request is { UpstreamProxy.Host: var host, Coverage: Coverage.WholeComputer { Apps: var apps } }
        && (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || (IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address)))
        && !apps.Any(rule => rule.Path == TrafficPath.Direct);

    /// <summary>Tor asks the system for the name of its proxy, and it has to get the real address.</summary>
    private static (IPEndPoint? Address, string? Name) AddressOf(UpstreamProxy? proxy)
    {
        if (proxy is null) return (null, null);
        if (IPAddress.TryParse(proxy.Host, out var address)) return (IPAddress.IsLoopback(address) ? null : new IPEndPoint(address, proxy.Port), null);
        return (null, PlanCheck.IsSite(SiteKind.Domain, proxy.Host) ? proxy.Host : null);
    }
}
