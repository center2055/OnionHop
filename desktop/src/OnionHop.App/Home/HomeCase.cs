using OnionHop.App.Shell;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;

namespace OnionHop.App.Home;

internal enum Covered
{
    /// <summary>What the user points at the ports, and nothing else.</summary>
    Ports,

    Browser,
    Apps,
    Computer,
}

/// <summary>What reaches the internet past Tor.</summary>
internal enum PastTor
{
    Nothing,

    /// <summary>Only the programs and websites that the user has left out.</summary>
    LeftOut,

    /// <summary>Whatever does not use Tor.</summary>
    Others,

    Everything,
}

/// <summary>What follows from the state for more than one part of the page. No part looks at the state in its own way.</summary>
internal sealed record HomeCase(Snapshot Now, AppSettings Settings, HomeFacts Facts)
{
    public ConnectionState State => Now.State;

    public bool IsOn => State is ConnectionState.Connected;

    /// <summary>Connected, but nobody knows whether the programs go through Tor (#83).</summary>
    public bool IsUnsure => IsOn && !StateWord.IsCertain(Now);

    /// <summary>Connected, and the tunnel has gone. It is being started again, and until then no program gets to Tor.</summary>
    public bool IsTunnelAway => IsOn && Now.Tunnel == TunnelCarrying.No;

    public FailureReport? Failure => (State as ConnectionState.Failed)?.Report;

    /// <summary>Was connected and is looking for Tor again.</summary>
    public bool IsAway => State is ConnectionState.Reconnecting;

    public bool IsWorking => State is ConnectionState.NeedsPermission or ConnectionState.Preparing or ConnectionState.Connecting or ConnectionState.Checking;

    /// <summary>Nothing gets out at all, so nothing goes past Tor either.</summary>
    public bool HasNoInternet => State is ConnectionState.NoInternet || Failure?.Main.Code is ReasonCode.NoNetwork or ReasonCode.NothingGetsOut;

    /// <summary>Nothing is lost while nothing runs, so the question waits as long as it has to.</summary>
    public bool AsksFirst => Facts.AsksFirst && State is ConnectionState.Off or ConnectionState.Failed;

    public bool HasLeftovers => Now.CleanUpNeeded && (State is ConnectionState.Off || Failure is not null);

    public bool HidesRelays => Now.Route.Knowledge == RouteKnowledge.EngineDoesNotTell || Settings.Get(SettingsRegistry.Engine) == TorEngineKind.ArtiHop;

    /// <summary>What was asked for, and while nothing was, what the settings would ask for.</summary>
    public Covered Covered => Now.Coverage switch
    {
        Coverage.PortOnly => Covered.Ports,
        Coverage.Browser => IsProxyMissing ? Covered.Ports : Covered.Browser,
        Coverage.SomeApps => Covered.Apps,
        Coverage.WholeComputer => Covered.Computer,
        _ => Mode switch
        {
            CoverageMode.Apps => Covered.Apps,
            CoverageMode.Computer => Covered.Computer,
            _ => Settings.Get(SettingsRegistry.ProxyScope) == ProxyScope.Local || !Facts.HasSystemProxy ? Covered.Ports : Covered.Browser,
        },
    };

    /// <summary>What was chosen, unless this connection covers something else: only the browser this time, or a choice that it has not taken yet.</summary>
    public CoverageMode Mode => Now.Coverage switch
    {
        null => Settings.Get(SettingsRegistry.Coverage),
        Coverage.SomeApps => CoverageMode.Apps,
        Coverage.WholeComputer => CoverageMode.Computer,
        _ => CoverageMode.Browser,
    };

    /// <summary>The browser was meant to follow the proxy of the system, but that does not lead to us.</summary>
    public bool IsProxyMissing => Now.Coverage is Coverage.Browser && !Now.SystemProxyOn && (IsOn || IsAway);

    public bool IsInTunnel => Covered is Covered.Apps or Covered.Computer;

    /// <summary>It stays until the user disconnects, also while Tor is away. So nothing that belongs into it gets past Tor then, with or without the block.</summary>
    public bool HasTunnel => IsInTunnel && Now.Tunnel is TunnelCarrying.Yes or TunnelCarrying.NotSure;

    public int AppsThroughTor => Rules.Count(rule => rule.Path == TrafficPath.Tor);

    public bool HasDirectApps => Covered == Covered.Computer && Rules.Any(rule => rule.Path == TrafficPath.Direct);

    /// <summary>With Tor-only mode nothing is led past Tor, whatever the rules say.</summary>
    public bool HasDirectSites => IsInTunnel && Now.TorOnly == TorOnlyState.Off
        && (Settings.Get(SettingsRegistry.Sites).Any(rule => rule.Path == TrafficPath.Direct && HasList(rule.Kind, rule.Value))
            || (Settings.Get(SettingsRegistry.MyCountryDirect) && Settings.Get(SettingsRegistry.BridgeCountry) is { } country && HasList(SiteKind.Country, country)));

    /// <summary>The rules for websites are left out, because only a tunnel sees where a program goes.</summary>
    public bool HasUnusedSites => Facts.Unused.Any(unused => unused.Why == WhyUnused.NeedsTunnel);

    /// <summary>Some rules for whole countries and kinds of websites do nothing, so nothing goes past Tor because of them either (#68).</summary>
    public bool LacksLists => !Now.ListsLeftOut.IsEmpty;

    /// <summary>The block also stands while connected, but as long as the tunnel does too it stops nothing that anybody wants.</summary>
    public bool IsBlocked => Now.TrafficBlocked && (!IsOn || IsTunnelAway);

    /// <summary>A part of the block is missing. The rest still closes most of the network, so nobody knows what gets out.</summary>
    public bool HasHole => Now.Notices.HasFlag(ConnectionNotices.BlockDamaged);

    /// <summary>There is something that the user can take away to have the internet back, also one with a hole.</summary>
    public bool HasBlock => Now.HasBlock && !IsOn;

    /// <summary>Not only the programs that use Tor.</summary>
    public bool IsAllBlocked => IsBlocked && !Now.BlocksOnlyApps;

    /// <summary>Windows looks up the names of websites for all programs, so while no tunnel stands this block closes that for the others too.</summary>
    public bool LacksNames => IsBlocked && Now.BlocksOnlyApps && !HasTunnel;

    /// <summary>The Windows firewall lets out only Tor, connected or not (#94).</summary>
    public bool IsTorOnly => Now.TorOnly == TorOnlyState.On;

    /// <summary>What was left out goes through the program of the tunnel as well. Without that the block stops it too.</summary>
    public PastTor PastTor => Covered switch
    {
        _ when IsTorOnly || (IsAllBlocked && !HasTunnel) => PastTor.Nothing,
        _ when LacksNames => PastTor.Others,
        Covered.Computer when HasTunnel || (IsOn && !IsTunnelAway) => HasDirectApps || HasDirectSites ? PastTor.LeftOut : PastTor.Nothing,
        Covered.Apps when AppsThroughTor > 0 && (HasTunnel || IsBlocked || (IsOn && !IsTunnelAway)) => PastTor.Others,
        Covered.Browser or Covered.Ports when IsOn || IsAway => PastTor.Others,

        // It stays when a changed setting starts Tor again, so the browser waits for us then.
        _ when Now.SystemProxyOn => PastTor.Others,
        _ => PastTor.Everything,
    };

    /// <summary>The way that is being used or tried.</summary>
    public Way? Way => State switch
    {
        ConnectionState.Connected connected => connected.Way,
        ConnectionState.Connecting connecting => connecting.Now.Way,
        ConnectionState.Checking checking => checking.Now.Way,
        ConnectionState.Reconnecting { Now: { } attempt } => attempt.Way,
        _ => null,
    };

    /// <summary>No bridge was tried, so a sentence about a bridge that does not answer would be wrong.</summary>
    public bool WasOnlyDirect => Now.Attempts.IsEmpty
        ? Settings.Get(SettingsRegistry.Bridges) == BridgeUse.Never
        : Now.Attempts.All(attempt => attempt.Way.Transport == Transport.Direct);

    private bool HasList(SiteKind kind, string value) => SiteList.NameFor(kind, value) is not { } name || !Now.ListsLeftOut.Contains(name);

    private IEnumerable<AppRule> Rules => Now.Coverage switch
    {
        Coverage.SomeApps some => some.Apps,
        Coverage.WholeComputer computer => computer.Apps,
        _ => Settings.Get(SettingsRegistry.Apps),
    };
}
