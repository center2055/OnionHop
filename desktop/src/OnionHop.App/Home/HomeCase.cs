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

/// <summary>What follows from the state for more than one part of the page. No part looks at the state in its own way.</summary>
internal sealed record HomeCase(Snapshot Now, AppSettings Settings, HomeFacts Facts)
{
    public ConnectionState State => Now.State;

    public bool IsOn => State is ConnectionState.Connected;

    /// <summary>Connected, but nobody knows whether the programs go through Tor (#83).</summary>
    public bool IsUnsure => IsOn && !StateWord.IsCertain(Now);

    public FailureReport? Failure => (State as ConnectionState.Failed)?.Report;

    /// <summary>Was connected and is looking for Tor again.</summary>
    public bool IsAway => State is ConnectionState.Reconnecting;

    public bool IsWorking => State is ConnectionState.NeedsPermission or ConnectionState.Preparing or ConnectionState.Connecting or ConnectionState.Checking;

    /// <summary>Nothing gets out at all, so nothing goes past Tor either.</summary>
    public bool HasNoInternet => State is ConnectionState.NoInternet || Failure?.Main.Code is ReasonCode.NoNetwork or ReasonCode.NothingGetsOut;

    /// <summary>Nothing is lost while nothing runs, so the question waits as long as it has to.</summary>
    public bool AsksFirst => Facts.AsksFirst && State is ConnectionState.Off or ConnectionState.Failed;

    public bool HasLeftovers => Now.CleanUpNeeded && (State is ConnectionState.Off || Failure is not null);

    public int? BrokenAt => Failure is null ? null : HidesRelays && Failure.BrokeAt is not RouteStop.Internet ? Math.Min((int)Failure.BrokeAt, 1) : (int)Failure.BrokeAt;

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

    public int AppsThroughTor => Rules.Count(rule => rule.Path == TrafficPath.Tor);

    public bool HasDirectApps => Covered == Covered.Computer && Rules.Any(rule => rule.Path == TrafficPath.Direct);

    public bool HasDirectSites => Covered == Covered.Computer
        && (Settings.Get(SettingsRegistry.Sites).Any(rule => rule.Path == TrafficPath.Direct)
            || (Settings.Get(SettingsRegistry.MyCountryDirect) && Settings.Get(SettingsRegistry.BridgeCountry) is not null));

    /// <summary>The block also stands while connected, but then it stops nothing that anybody wants.</summary>
    public bool IsBlocked => Now.TrafficBlocked && !IsOn;

    /// <summary>Not only the programs that use Tor. A block without a connection can only be left over, and that stops everything.</summary>
    public bool IsAllBlocked => IsBlocked && (Covered != Covered.Apps || State is ConnectionState.Off);

    /// <summary>Something reaches the internet past Tor right now.</summary>
    public bool HasDirectTraffic => !HasNoInternet && !(State is ConnectionState.Off && IsBlocked)
        && (!(IsOn || IsAllBlocked) || Covered != Covered.Computer || ((HasDirectApps || HasDirectSites) && Failure is null));

    /// <summary>A bar at the end of the line: what should go through Tor gets nowhere.</summary>
    public bool IsShut => (IsBlocked || IsAway) && BrokenAt != (int)RouteStop.Internet;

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

    private IEnumerable<AppRule> Rules => Now.Coverage switch
    {
        Coverage.SomeApps some => some.Apps,
        Coverage.WholeComputer computer => computer.Apps,
        _ => Settings.Get(SettingsRegistry.Apps),
    };
}
