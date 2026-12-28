using System.Collections.Immutable;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Net;
using OnionHop.Core.Runtime;
using OnionHop.Core.Storage;
using OnionHop.Tunnel;

namespace OnionHop.Core.Settings;

/// <summary>Why a choice does not count in a connection.</summary>
public enum WhyUnused
{
    /// <summary>With a bridge, the bridge is the first relay. The choice still counts for a try without one.</summary>
    BridgeIsFirstRelay,

    /// <summary>A single relay is chosen, so its country does not matter.</summary>
    RelayIsChosen,

    /// <summary>It says which kind of bridge comes first, but there is only one way or no order.</summary>
    WayIsChosen,

    /// <summary>None of the chosen bridges knows this.</summary>
    NotForTheseBridges,

    /// <summary>The AMP cache works only with a front of Google (#71).</summary>
    AmpCacheHasItsFront,

    /// <summary>Snowflake is not tried, because it cannot go through an HTTPS proxy.</summary>
    NoSnowflakeThroughHttpsProxy,

    ArtiHopDecides,

    /// <summary>Nobody has said which country is "my country".</summary>
    CountryIsMissing,

    /// <summary>A rule for a site needs somebody who sees all connections. The proxy of the system is only used by programs that want to.</summary>
    NeedsTunnel,

    /// <summary>Which sites belong to a country or a kind stands in lists, and they come with step 22.</summary>
    ListsComeLater,
}

/// <summary>A choice of the user that this connection cannot follow. Whoever connects says it: nothing is dropped in silence.</summary>
public sealed record UnusedSetting(Setting Setting, WhyUnused Why);

/// <summary>What to connect with, and what of the settings does not count in it.</summary>
public sealed record SettledRequest(ConnectionRequest Request, ImmutableArray<UnusedSetting> Unused);

/// <summary>
/// Turns what the user has set into one connection. The app and the command line both ask here, so they take the same way
/// (#89).
/// </summary>
public static class RequestFrom
{
    /// <summary>A timer cannot wait longer. That is as good as no limit.</summary>
    private static readonly TimeSpan NoLimit = TimeSpan.FromDays(49);

    /// <param name="settings">With the login for the proxy, as <see cref="UserData"/> gives it.</param>
    /// <param name="own">The user's own bridges.</param>
    /// <param name="cards">The network adapters. Only asked if Tor is shared on one of them.</param>
    /// <param name="system">On which system. Null: this one.</param>
    /// <exception cref="ReasonException">Two choices contradict each other, or something is missing that was chosen.</exception>
    public static SettledRequest Settings(AppSettings settings, OwnBridges own, Func<IEnumerable<NetworkCard>> cards, SystemKind? system = null)
    {
        var unused = ImmutableArray.CreateBuilder<UnusedSetting>();
        var coverage = CoverageOf(settings);
        var bridges = BridgesOf(settings, own, unused);
        var request = new ConnectionRequest(
            coverage,
            bridges,
            RouteOf(settings, bridges.Policy, unused),
            settings.Get(SettingsRegistry.Engine),
            Block: settings.Get(SettingsRegistry.Block) && CanBlockFor(coverage, system ?? Systems.Current),
            ShareOf(settings, cards),
            ProxyOf(settings),
            SitesOf(settings, hasTunnel: coverage is Coverage.SomeApps or Coverage.WholeComputer, unused),
            new ExpertOptions(
                settings.Get(SettingsRegistry.SocksPort),
                settings.Get(SettingsRegistry.HttpPort),
                settings.Get(SettingsRegistry.Timeout) is { } seconds ? seconds == 0 ? NoLimit : TimeSpan.FromSeconds(seconds) : null,
                new TorOptions(
                    settings.Get(SettingsRegistry.TorIpv6),
                    settings.Get(SettingsRegistry.TorPadding),
                    settings.Get(SettingsRegistry.CircuitMinutes),
                    settings.Get(SettingsRegistry.AllowedPorts)),
                new TunnelOptions(settings.Get(SettingsRegistry.TunnelStack), settings.Get(SettingsRegistry.TunnelMtu), settings.Get(SettingsRegistry.TunnelIpv6)))
            {
                OwnEndings = settings.Get(SettingsRegistry.OwnEndings),
            },
            AllowHomeNetwork: settings.Get(SettingsRegistry.HomeNetwork));

        if (request is { Engine: TorEngineKind.ArtiHop, Expert.Tor.Ipv6: not null }) unused.Add(new(SettingsRegistry.TorIpv6, WhyUnused.ArtiHopDecides));
        return new SettledRequest(request, unused.ToImmutable());
    }

    /// <summary>Only Windows knows from which program a connection comes when it decides whether to block it. Elsewhere it is all or nothing.</summary>
    private static bool CanBlockFor(Coverage coverage, SystemKind system) => coverage is Coverage.WholeComputer || (coverage is Coverage.SomeApps && system == SystemKind.Windows);

    private static Coverage CoverageOf(AppSettings settings) => (settings.Get(SettingsRegistry.Coverage), settings.Get(SettingsRegistry.ProxyScope)) switch
    {
        (CoverageMode.Apps, _) => new Coverage.SomeApps(settings.Get(SettingsRegistry.Apps)),
        (CoverageMode.Computer, _) => new Coverage.WholeComputer(settings.Get(SettingsRegistry.Apps)),
        (_, ProxyScope.Local) => new Coverage.PortOnly(),
        (_, var scope) => new Coverage.Browser(SocksOnly: scope == ProxyScope.Socks),
    };

    private static BridgeChoice BridgesOf(AppSettings settings, OwnBridges own, ImmutableArray<UnusedSetting>.Builder unused)
    {
        var first = settings.Get(SettingsRegistry.TryFirst);
        (BridgePolicy Policy, Transport? Kind) choice = settings.Get(SettingsRegistry.Bridges) switch
        {
            BridgeUse.Always => (BridgePolicy.Always, null),
            BridgeUse.Never => (BridgePolicy.Never, null),
            BridgeUse.Own => (BridgePolicy.Own, null),
            BridgeUse.Obfs4 => (BridgePolicy.OnlyKind, Transport.Obfs4),
            BridgeUse.WebTunnel => (BridgePolicy.OnlyKind, Transport.WebTunnel),
            BridgeUse.Snowflake => (BridgePolicy.OnlyKind, Transport.Snowflake),
            BridgeUse.Meek => (BridgePolicy.OnlyKind, Transport.Meek),
            BridgeUse.Plain => (BridgePolicy.OnlyKind, Transport.Plain),
            _ => first is null ? (BridgePolicy.Automatic, null) : (BridgePolicy.FirstKind, first),
        };

        // Without a usable one the choice stays: whoever wants only their own bridges must never get others (#70).
        var lines = choice.Policy == BridgePolicy.Own ? own.Usable : [];
        if (choice.Policy != BridgePolicy.Never && settings.Get(SettingsRegistry.UpstreamType) == UpstreamProxyType.Https)
        {
            var others = lines.RemoveAll(line => line.Transport == Transport.Snowflake);
            if (choice.Kind == Transport.Snowflake && choice.Policy == BridgePolicy.OnlyKind || others.IsEmpty && !lines.IsEmpty)
            {
                throw new ReasonException(new Reason(ReasonCode.UpstreamProxyFailed, "Snowflake cannot go through an HTTPS proxy"));
            }

            if (Reaches(Transport.Snowflake)) unused.Add(new(SettingsRegistry.UpstreamType, WhyUnused.NoSnowflakeThroughHttpsProxy));
            lines = others;
        }

        var ownFronts = settings.Get(SettingsRegistry.Fronts).Where(front => front.IsOn).Select(front => front.Name).ToImmutableArray();
        var viaAmpCache = settings.Get(SettingsRegistry.AmpCache);
        if (choice.Policy != BridgePolicy.Never)
        {
            // Own lines are used exactly as they are.
            var changesLines = choice.Policy != BridgePolicy.Own;
            if (first is not null && choice.Policy != BridgePolicy.FirstKind) unused.Add(new(SettingsRegistry.TryFirst, WhyUnused.WayIsChosen));
            if (viaAmpCache && !(changesLines && Reaches(Transport.Snowflake))) unused.Add(new(SettingsRegistry.AmpCache, WhyUnused.NotForTheseBridges));
            if (!ownFronts.IsEmpty)
            {
                if (!changesLines || !(Reaches(Transport.Snowflake) || Reaches(Transport.Meek))) unused.Add(new(SettingsRegistry.Fronts, WhyUnused.NotForTheseBridges));
                else if (viaAmpCache && Reaches(Transport.Snowflake)) unused.Add(new(SettingsRegistry.Fronts, WhyUnused.AmpCacheHasItsFront));
            }
        }

        return new BridgeChoice(choice.Policy, choice.Kind, lines, ownFronts, viaAmpCache, settings.Get(SettingsRegistry.BridgeCountry));

        bool Reaches(Transport kind) => choice.Policy switch
        {
            BridgePolicy.OnlyKind => choice.Kind == kind,
            BridgePolicy.Own => lines.Any(line => line.Transport == kind),
            _ => true,
        };
    }

    private static RouteChoice RouteOf(AppSettings settings, BridgePolicy bridges, ImmutableArray<UnusedSetting>.Builder unused)
    {
        var first = Pin(SettingsRegistry.EntryRelay, SettingsRegistry.EntryCountry);
        var exit = Pin(SettingsRegistry.ExitRelay, SettingsRegistry.ExitCountry);
        if (first is not null && bridges != BridgePolicy.Never)
        {
            unused.Add(new(first is RelayPin.Relay ? SettingsRegistry.EntryRelay : SettingsRegistry.EntryCountry, WhyUnused.BridgeIsFirstRelay));
            if (bridges is BridgePolicy.Always or BridgePolicy.OnlyKind or BridgePolicy.Own) first = null;
        }

        return new RouteChoice(first, exit, settings.Get(SettingsRegistry.ExitMayChange));

        RelayPin? Pin(Setting<string?> relay, Setting<string?> country)
        {
            var (fingerprint, code) = (settings.Get(relay), settings.Get(country));
            if (fingerprint is null) return code is null ? null : new RelayPin.Country(code);
            if (code is not null) unused.Add(new(country, WhyUnused.RelayIsChosen));
            return new RelayPin.Relay(fingerprint);
        }
    }

    private static LanShare? ShareOf(AppSettings settings, Func<IEnumerable<NetworkCard>> cards)
    {
        if (!settings.Get(SettingsRegistry.ShareLan)) return null;
        if (settings.Get(SettingsRegistry.ShareInterface) is not { } wanted) return new LanShare(null);

        // Never on all of them instead: on a router that would be the side towards the internet too.
        return new LanShare(LanAddressFinder.Named(cards(), wanted)?.Address
            ?? throw new ReasonException(new Reason(ReasonCode.ShareAddressGone)));
    }

    /// <summary>The proxy that all of OnionHop goes through where it goes past Tor. Null: none.</summary>
    /// <param name="settings">With its login, as <see cref="UserData"/> gives it.</param>
    /// <exception cref="ReasonException">One is chosen, but it has no address. To go without it would show what it is there to hide.</exception>
    public static UpstreamProxy? ProxyOf(AppSettings settings)
    {
        UpstreamProxyKind? kind = settings.Get(SettingsRegistry.UpstreamType) switch
        {
            UpstreamProxyType.Socks5 => UpstreamProxyKind.Socks5,
            UpstreamProxyType.Https => UpstreamProxyKind.Https,
            _ => null,
        };
        if (kind is null) return null;
        var address = settings.Get(SettingsRegistry.UpstreamAddress) ?? throw new ReasonException(new Reason(ReasonCode.UpstreamProxyFailed, "The proxy has no address"));
        var login = settings.Get(SettingsRegistry.UpstreamLogin);
        return new UpstreamProxy(kind.Value, address.Host, address.Port, login?.User, login?.Password);
    }

    private static ImmutableArray<SiteRule> SitesOf(AppSettings settings, bool hasTunnel, ImmutableArray<UnusedSetting>.Builder unused)
    {
        var sites = settings.Get(SettingsRegistry.Sites);
        if (!hasTunnel && !sites.IsEmpty) unused.Add(new(SettingsRegistry.Sites, WhyUnused.NeedsTunnel));
        if (hasTunnel && sites.Any(rule => rule.Kind is SiteKind.Country or SiteKind.Category)) unused.Add(new(SettingsRegistry.Sites, WhyUnused.ListsComeLater));
        if (!settings.Get(SettingsRegistry.MyCountryDirect)) return sites;
        if (!hasTunnel) unused.Add(new(SettingsRegistry.MyCountryDirect, WhyUnused.NeedsTunnel));
        if (settings.Get(SettingsRegistry.BridgeCountry) is not { } country)
        {
            if (hasTunnel) unused.Add(new(SettingsRegistry.MyCountryDirect, WhyUnused.CountryIsMissing));
            return sites;
        }

        if (hasTunnel) unused.Add(new(SettingsRegistry.MyCountryDirect, WhyUnused.ListsComeLater));

        // A rule that the user has written for this country counts more.
        var mine = new SiteRule(SiteKind.Country, country.ToLowerInvariant(), TrafficPath.Direct);
        return sites.Any(rule => RuleForms.IdentityOf(rule) == RuleForms.IdentityOf(mine)) ? sites : sites.Add(mine);
    }
}
