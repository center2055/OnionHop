using System.Net;
using Avalonia.Headless.XUnit;
using OnionHop.App.Home;
using OnionHop.App.Shell;
using OnionHop.App.Start;
using OnionHop.App.Tests.Look;
using OnionHop.App.Tests.Shell;
using OnionHop.App.Tests.Start;
using OnionHop.Core.Bridges;
using OnionHop.Core.Bridges.Supply;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;
using Colours = OnionHop.Core.Settings.Theme;

namespace OnionHop.App.Tests.Home;

/// <summary>The page Home as it looked when somebody has last put it beside the drawing. See <see cref="StoredPicturesTests"/>.</summary>
public sealed class HomePicturesTests
{
    public static TheoryData<string, string, Colours, int, int, int> All => new()
    {
        { "off", "en", Colours.Dark, 100, 1000, 680 },
        { "off", "de", Colours.Light, 100, 1000, 680 },
        { "off", "fa", Colours.Dark, 100, 1000, 680 },
        { "connecting", "en", Colours.Dark, 100, 1000, 680 },
        { "connecting", "de", Colours.Light, 100, 760, 560 },
        { "connecting", "fa", Colours.Light, 150, 1500, 1020 },
        { "direct", "en", Colours.Dark, 100, 1000, 680 },
        { "direct", "en", Colours.Dark, 100, 760, 560 },
        { "direct", "en", Colours.Light, 100, 1500, 960 },
        { "bridge", "en", Colours.Light, 100, 1000, 680 },
        { "bridge", "de", Colours.Dark, 150, 1000, 680 },
        { "bridge", "fa", Colours.Dark, 150, 760, 1300 },
        { "away", "en", Colours.Dark, 100, 1000, 680 },
        { "away", "de", Colours.Light, 150, 1000, 680 },
        { "away", "fa", Colours.Dark, 100, 1000, 680 },
        { "offline", "en", Colours.Light, 100, 1000, 680 },
        { "failed", "en", Colours.Dark, 100, 1000, 680 },
        { "failed", "de", Colours.Dark, 150, 760, 1300 },
        { "failed", "fa", Colours.Light, 100, 760, 560 },
        { "failed", "de", Colours.Dark, 150, 1000, 680 },
        { "no traffic", "en", Colours.Dark, 100, 1000, 680 },
        { "artihop", "en", Colours.Dark, 100, 1000, 680 },
        { "artihop", "fa", Colours.Light, 150, 1000, 680 },
        { "long names", "de", Colours.Light, 100, 760, 560 },
        { "long names", "ru", Colours.Dark, 150, 1000, 680 },
        { "first", "en", Colours.Dark, 100, 1000, 680 },
        { "first", "de", Colours.Light, 150, 1000, 1000 },
        { "first", "fa", Colours.Dark, 100, 760, 560 },
        { "import", "en", Colours.Dark, 100, 1000, 680 },
        { "scanner", "de", Colours.Dark, 100, 1000, 680 },
        { "new bridges", "en", Colours.Dark, 100, 1000, 680 },
        { "new bridges", "de", Colours.Light, 150, 760, 1300 },
        { "bridges came", "de", Colours.Dark, 100, 1000, 680 },
        { "tunnel away", "en", Colours.Dark, 100, 1000, 680 },
        { "tunnel", "en", Colours.Dark, 100, 1000, 680 },
        { "tunnel", "de", Colours.Light, 100, 760, 560 },
        { "tunnel back", "de", Colours.Dark, 100, 1000, 680 },
        { "tunnel left", "en", Colours.Light, 100, 1000, 680 },
        { "apps blocked", "de", Colours.Light, 100, 1000, 680 },
        { "blocked", "en", Colours.Dark, 100, 1000, 680 },
        { "tor only", "en", Colours.Light, 100, 1000, 680 },
        { "sites unused", "de", Colours.Light, 100, 760, 560 },
        { "not taken", "de", Colours.Light, 100, 760, 560 },
        { "way", "en", Colours.Dark, 100, 1000, 680 },
        { "exit", "de", Colours.Light, 100, 1000, 680 },
        { "shared", "en", Colours.Dark, 100, 1000, 680 },
    };

    [AvaloniaTheory]
    [MemberData(nameof(All))]
    public async Task It_looks_as_it_did(string state, string language, Colours theme, int textSize, int width, int height)
    {
        await using var bench = await AppBench.OpenAsync(SettingsFor(state, Stage.Settings(language, theme, textSize)), first: FirstFor(state));

        // On every system the same: the real one has this bar only on Windows.
        bench.Window.HasOwnBar = true;
        (bench.Window.MinWidth, bench.Window.MinHeight, bench.Window.Width, bench.Window.Height) = (0, 0, width, height);
        bench.Window.Show();
        bench.Settle();
        if (state == "sites unused") bench.Home.TellUnused([new UnusedSetting(SettingsRegistry.Sites, WhyUnused.NeedsTunnel)]);
        if (state == "tunnel back") Show(bench, StateFor("tunnel away"));
        Show(bench, StateFor(state));
        if (state == "not taken") bench.Home.TellNotTaken(new Reason(ReasonCode.HelperDidNotStart));
        if (state is "scanner" or "new bridges" or "bridges came") bench.Home.DoCommand.Execute(bench.Home.Ui.Buttons[0]);
        if (state == "bridges came")
        {
            bench.Connection.OnAskTor = _ => Task.FromResult<TorsAnswer?>(new TorsAnswer.Bridges(BridgeSheetTests.Two, IsClockWrong: false));
            bench.Home.DoCommand.Execute(bench.Home.Sheet!.Buttons[0]);
        }

        if (state == "way") bench.Home.Choices.Open = HomeList.Way;
        if (state == "exit") bench.Home.Choices.Open = HomeList.Exit;

        StoredPicture.Compare($"home-{state.Replace(' ', '-')}-{language}-{theme}-{textSize}-{width}".ToLowerInvariant(), bench.Picture());
    }

    /// <summary>With the time and the speed of the drawing.</summary>
    private static void Show(AppBench bench, Snapshot now)
    {
        if (now.Traffic is { } traffic)
        {
            bench.Time.Advance(TimeSpan.FromMinutes(12));
            bench.Tell(now with { Traffic = new TrafficCount(traffic.Down - 1_200_000, traffic.Up - 84_000) });
            bench.Time.Advance(TimeSpan.FromSeconds(1) - SnapshotSource.Pause);
            bench.Tell(now);
        }
        else
        {
            bench.Tell(now);
        }
    }

    private static Snapshot StateFor(string state) => state switch
    {
        "connecting" => Homes.In(new ConnectionState.Connecting(Homes.Try(Homes.Snowflake, AttemptResult.Running, 48), 3)) with
        {
            Coverage = new Coverage.Browser(),
            Attempts = [Homes.Try(Way.Direct, AttemptResult.Failed, 0, ReasonCode.NothingAnswered), Homes.Try(Homes.By(Transport.Obfs4), AttemptResult.Failed, 5, ReasonCode.HandshakeNotFinished), Homes.Try(Homes.Snowflake, AttemptResult.Running, 48)],
        },
        "direct" or "exit" => Homes.Connected(isDirect: true),
        "bridge" or "way" => Homes.Connected(),
        "shared" => Homes.Connected() with { Ports = new LocalPorts(9050, 9080, [new IPEndPoint(IPAddress.Parse("192.0.2.7"), 9050)]) },
        "away" => Homes.In(new ConnectionState.Reconnecting(new Reason(ReasonCode.EngineStopped), Homes.Try(Homes.Snowflake, AttemptResult.Running, 34), null)) with
        {
            Coverage = new Coverage.WholeComputer(Homes.Apps),
            TrafficBlocked = true,
            Attempts = [Homes.Try(Homes.Snowflake, AttemptResult.Works, 100), Homes.Try(Homes.Snowflake, AttemptResult.Running, 34)],
        },
        // The tunnel stands and there is no block.
        "offline" => Homes.Connected(new Coverage.WholeComputer([])) with { State = Snapshots.Reconnecting.State, Attempts = [Homes.Try(Homes.Snowflake, AttemptResult.Works, 100)] },
        "tunnel away" => Homes.Connected(new Coverage.WholeComputer([])) with { Tunnel = TunnelCarrying.No, TrafficBlocked = true },
        // What the version without a block shows right after the first connect.
        "tunnel" => Homes.Connected(new Coverage.WholeComputer([Homes.App("game.exe", TrafficPath.Direct)])) with { Notices = ConnectionNotices.OldConnections | ConnectionNotices.ForeignProxy },
        "tunnel back" => Homes.Connected(new Coverage.WholeComputer([])) with { Tunnel = TunnelCarrying.NotSure, Notices = ConnectionNotices.WereOutside | ConnectionNotices.OldConnections },
        "tunnel left" => Homes.Failed(ReasonCode.HelperTooSlow) with { CleanUpNeeded = true, RepairNeeded = true },
        "blocked" => Snapshot.Off with { TrafficBlocked = true },
        "apps blocked" => Snapshot.Off with { TrafficBlocked = true, BlocksOnlyApps = true },
        "tor only" => Snapshots.Off with { TorOnly = TorOnlyState.On },
        "failed" or "new bridges" or "bridges came" => Homes.Failed(
            ReasonCode.NothingAnswered,
            Homes.Try(Way.Direct, AttemptResult.Failed, 0, ReasonCode.NothingAnswered),
            Homes.Try(Homes.By(Transport.Obfs4), AttemptResult.Failed, 5, ReasonCode.HandshakeNotFinished),
            Homes.Try(Homes.By(Transport.WebTunnel), AttemptResult.Failed, 0, ReasonCode.NothingAnswered),
            Homes.Try(Homes.Snowflake, AttemptResult.Failed, 10, ReasonCode.HandshakeNotFinished)),
        // It broke behind the exit, so no relay is marked.
        "no traffic" => Homes.Failed(ReasonCode.NoTraffic, Homes.Try(Way.Direct, AttemptResult.Failed, 100, ReasonCode.NoTraffic)),
        "artihop" => Homes.Connected(isDirect: true) with { Route = RouteInfo.Unknown with { Knowledge = RouteKnowledge.EngineDoesNotTell }, State = new ConnectionState.Connected(Homes.Noon, Way.Direct, null) },
        "long names" => Homes.Connected(isDirect: true) with
        {
            Route = new RouteInfo(RouteKnowledge.Known, new RelayHop("bear", "GB"), FirstIsBridge: false, new RelayHop("tulip", "BA"), new RelayHop("kestrel", "AE")),
        },
        "scanner" => Homes.Failed(ReasonCode.EngineMissing),
        "sites unused" or "not taken" => Homes.Connected(),
        _ => Snapshots.Off,
    };

    private static AppSettings SettingsFor(string state, AppSettings settings) => state switch
    {
        "away" or "tunnel away" => settings.With(SettingsRegistry.Coverage, CoverageMode.Computer).With(SettingsRegistry.Block, true),
        "bridges came" => settings.With(SettingsRegistry.Bridges, BridgeUse.Never),
        "blocked" or "not taken" => settings.With(SettingsRegistry.Coverage, CoverageMode.Computer),
        "apps blocked" => settings.With(SettingsRegistry.Coverage, CoverageMode.Apps),
        "offline" or "tunnel" or "tunnel back" or "tunnel left" => settings.With(SettingsRegistry.Coverage, CoverageMode.Computer).With(SettingsRegistry.Block, false),
        "way" => settings.With(SettingsRegistry.Bridges, BridgeUse.Snowflake),
        "exit" => settings.With(SettingsRegistry.ExitCountry, "AT"),
        _ => settings,
    };

    private static FirstOpening? FirstFor(string state) => state switch
    {
        "first" => new FirstOpening(IsNew: true, Taken: null),
        "import" => new FirstOpening(IsNew: false, Homes.Report),
        _ => null,
    };
}
