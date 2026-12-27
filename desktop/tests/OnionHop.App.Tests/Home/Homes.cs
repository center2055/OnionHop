using System.Collections.Immutable;
using System.Net;
using OnionHop.App.Home;
using OnionHop.App.Languages;
using OnionHop.App.Tests.Look;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Import;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;

namespace OnionHop.App.Tests.Home;

/// <summary>What the page Home is shown with in the tests: the same examples as in the drawing.</summary>
internal static class Homes
{
    public static readonly DateTimeOffset Noon = new(2026, 10, 3, 12, 0, 0, TimeSpan.Zero);

    public static Way Snowflake { get; } = new(Transport.Snowflake, BridgeOrigin.Known);

    public static HomeFacts Facts { get; } = new() { Now = Noon.AddMinutes(24), System = SystemKind.Windows, Down = 1_200_000, Up = 84_000 };

    /// <summary>Bridge, Netherlands, Austria.</summary>
    public static RouteInfo WithBridge { get; } =
        new(RouteKnowledge.Known, new RelayHop(null, null), FirstIsBridge: true, new RelayHop("tulip", "NL"), new RelayHop("kestrel", "AT"));

    public static RouteInfo WithoutBridge { get; } =
        new(RouteKnowledge.Known, new RelayHop("bear", "DE"), FirstIsBridge: false, new RelayHop("tulip", "NL"), new RelayHop("kestrel", "AT"));

    public static AppSettings Settings(CoverageMode mode = CoverageMode.Browser) => Stage.Settings().With(SettingsRegistry.Coverage, mode).With(SettingsRegistry.Apps, Apps);

    public static ImmutableArray<AppRule> Apps { get; } = [App("mail.exe", TrafficPath.Tor), App("chat.exe", TrafficPath.Tor)];

    public static AppRule App(string name, TrafficPath path) => new(new AppMatcher(MatchKind.Name, name), path);

    public static Snapshot In(ConnectionState state) => Snapshot.Off with { State = state };

    public static Snapshot Connected(Coverage? coverage = null, bool isDirect = false) => In(new ConnectionState.Connected(Noon, isDirect ? Way.Direct : Snowflake, new ExitInfo(IPAddress.Parse("192.0.2.44"), "AT"))) with
    {
        Coverage = coverage ?? new Coverage.Browser(),
        Route = isDirect ? WithoutBridge : WithBridge,
        Ports = new LocalPorts(9050, 9080, []),
        SystemProxyOn = coverage is null or Coverage.Browser,
        Tunnel = coverage is Coverage.SomeApps or Coverage.WholeComputer ? TunnelCarrying.Yes : TunnelCarrying.NotApplicable,
        Traffic = new TrafficCount(76_000_000, 5_100_000),
        Attempts = [Try(isDirect ? Way.Direct : Snowflake, AttemptResult.Works, 100)],
    };

    public static Attempt Try(Way way, AttemptResult result, int percent, ReasonCode? why = null, int seconds = 45) => new(
        1, way, AttemptOrigin.General, Noon, TimeSpan.FromSeconds(seconds), percent, default, 0, null, result, why is { } code ? new Reason(code) : null);

    public static Way By(Transport kind) => kind == Transport.Direct ? Way.Direct : new Way(kind, BridgeOrigin.Known);

    public static Snapshot Failed(ReasonCode code, params ReadOnlySpan<Attempt> tries) => In(new ConnectionState.Failed(FailureReport.Of(new Reason(code)))) with { Attempts = [.. tries] };

    /// <summary>What a user of 3.x brings who has changed a few things.</summary>
    public static ImportReport Report { get; } = new(
    [
        new ImportRow(ImportOutcome.Taken, "look.theme", null, "dark"),
        new ImportRow(ImportOutcome.Changed, "traffic.apps", ImportReason.BrowsersHaveLines),
        new ImportRow(ImportOutcome.Changed, "proxy.scope", ImportReason.SystemProxyWasNoChoice),
        new ImportRow(ImportOutcome.Gone, "MiddleRelay", ImportReason.MiddleRelay),
        new ImportRow(ImportOutcome.Gone, "MiddleCountry", ImportReason.MiddleRelay),
    ])
    {
        NewBridges = 12,
        UnusableBridges = 1,
    };

    public static HomeUi Show(Snapshot now, AppSettings? settings = null, string language = "en", HomeFacts? facts = null) =>
        HomeText.From(now, settings ?? Settings(), Texts.Of(Language.All.First(known => known.Code == language)), facts ?? Facts);
}
