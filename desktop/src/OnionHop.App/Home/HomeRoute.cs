using System.Collections.Immutable;
using OnionHop.App.Controls;
using OnionHop.App.Languages;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;

namespace OnionHop.App.Home;

/// <summary>
/// The way through Tor. Relays stand there only if Tor has told them. Before that the boxes show what the user has chosen,
/// and nothing invented.
/// </summary>
internal static class HomeRoute
{
    private const int First = 1, Middle = 2, Exit = 3;

    public static RelayRoute Of(HomeCase home, Texts texts)
    {
        var boxes = home.IsOn ? RealRelays(home, texts) : ChosenRelays(home, texts);
        var (next, broken) = (NextOf(home), BrokenAt(home));
        if (home.HidesRelays)
        {
            boxes = [boxes[0] with { Label = texts["route.tor"], Value = home.IsOn ? texts["route.hidden"] : boxes[0].Value, Tip = texts["route.hiddenTip"], IsPlan = !home.IsOn }];
            (next, broken) = (Math.Min(next, First), Math.Min(broken, First));
        }

        return new RelayRoute(
            [
                .. boxes.Select(box => box.Place == broken ? box with { Value = texts["route.here"], IsPlan = false, IsWarm = true } : box with { IsNext = box.Place == next })
                    .Select(box => box with { Tip = box.Tip ?? box.Value }),
            ],
            IsCertain: home is { IsOn: true, IsUnsure: false });
    }

    /// <summary>Who goes past Tor. While nothing runs the headline says it.</summary>
    public static string NoteOf(HomeCase home, Texts texts)
    {
        var (blocked, all) = (home.IsBlocked, home.IsAllBlocked);
        var others = home.Covered == Covered.Ports ? texts["note.rest"] : texts["note.others"];
        var some = home is { HasDirectApps: false, HasDirectSites: true } ? texts["note.someSites"] : texts["note.some"];
        return home switch
        {
            { State: ConnectionState.Off } when !blocked => "",
            { HasNoInternet: true } or { HasLeftovers: true, Failure: null } => "",
            { HasDirectTraffic: false } => !all ? "" : texts[home.IsWorking ? "note.blockedUntil" : "note.blocked"],
            { IsOn: true, Covered: Covered.Computer } => some,
            { IsOn: true, Covered: Covered.Apps, AppsThroughTor: 0 } => texts["note.all"],
            { IsOn: true } => others,
            { IsAway: true } when blocked || !home.IsInTunnel => others,
            { IsWorking: true } when !blocked => texts["note.until"],
            _ when blocked => all ? some : others,
            _ => texts["note.all"],
        };
    }

    /// <summary>
    /// The relay that Tor is on its way to, or 0. Up to 15 percent it looks for the first one, then it loads the list of all
    /// relays, and from 75 on it builds the route.
    /// </summary>
    private static int NextOf(HomeCase home)
    {
        return home.State switch
        {
            ConnectionState.Connecting connecting => PlaceOf(connecting.Now.Percent),
            ConnectionState.Reconnecting { Now: { } attempt } => PlaceOf(attempt.Percent),
            ConnectionState.Checking => Exit,
            _ => 0,
        };

        static int PlaceOf(int percent) => percent switch { <= 0 => 0, < 15 => First, < 75 => Middle, _ => Exit };
    }

    /// <summary>The relay where it went wrong, or 0: on this computer or behind the exit. Then a mark would blame the wrong one, and the headline says it.</summary>
    private static int BrokenAt(HomeCase home) => home.Failure?.BrokeAt is { } stop and not (RouteStop.ThisComputer or RouteStop.Internet) ? (int)stop : 0;

    private static ImmutableArray<RelayBox> RealRelays(HomeCase home, Texts texts)
    {
        var (route, exit) = (home.Now.Route, (home.State as ConnectionState.Connected)?.Exit);
        var kind = home.Way?.Transport;
        var first = route.FirstIsBridge || kind is not (null or Transport.Direct)
            ? new RelayBox(First, texts["route.bridge"], BridgeKinds.NameOf(kind ?? Transport.Plain, texts), BridgeKinds.TipOf(kind, texts), CanChoose: true)
            : Relay(First, texts["route.first"], route.First, null, canChoose: true);
        return
        [
            first,
            Relay(Middle, texts["route.middle"], route.Middle, null, canChoose: false) with { Tip = texts["route.middleTip"] },
            Relay(Exit, texts["route.exit"], route.Exit, exit?.Country, canChoose: true),
        ];

        RelayBox Relay(int place, string label, RelayHop? hop, string? otherCountry, bool canChoose) => (hop?.Country ?? otherCountry) is { } country
            ? new RelayBox(place, label, texts.Language.CountryName(country), Joined(hop?.Name, texts["route.estimate"]), canChoose)
            : new RelayBox(place, label, hop?.Name ?? texts["route.unknown"], CanChoose: canChoose, IsPlan: hop is null);

        string Joined(string? name, string estimate) => name is null ? estimate : $"{texts.Language.Isolated(name)}. {estimate}";
    }

    private static ImmutableArray<RelayBox> ChosenRelays(HomeCase home, Texts texts)
    {
        var settings = home.Settings;
        var use = settings.Get(SettingsRegistry.Bridges);
        var way = home.Way ?? (home.IsAway ? home.Now.Attempts.LastOrDefault()?.Way : null);
        var kind = way is null ? BridgeKinds.KindOf(use) : way.Transport;
        var isBridge = kind is not (null or Transport.Direct)
            || (way is null && (use is BridgeUse.Always or BridgeUse.Own || home.Failure?.Main.Code is ReasonCode.NoBridges or ReasonCode.OwnBridgesInvalid || HasBridgeFailed(home)));
        var value = kind is { } known and not Transport.Direct ? BridgeKinds.NameOf(known, texts) : use switch
        {
            BridgeUse.Always => texts["route.anyBridge"],
            BridgeUse.Own => texts["route.ownBridges"],
            BridgeUse.Never => Chosen(SettingsRegistry.EntryRelay, SettingsRegistry.EntryCountry) ?? texts["route.automatic"],
            _ => texts["route.automatic"],
        };
        var isTried = home.State is ConnectionState.Connecting { Now.Percent: > 0 } or ConnectionState.Checking;
        return
        [
            new RelayBox(First, texts[isBridge ? "route.bridge" : "route.first"], value, BridgeKinds.TipOf(kind, texts), CanChoose: true, IsPlan: !isTried),
            new RelayBox(Middle, texts["route.middle"], texts["route.torChooses"], texts["route.middleTip"], IsPlan: true),
            new RelayBox(Exit, texts["route.exit"], Chosen(SettingsRegistry.ExitRelay, SettingsRegistry.ExitCountry) ?? texts["route.anyCountry"], CanChoose: true, IsPlan: true),
        ];

        string? Chosen(Setting<string?> relay, Setting<string?> country) =>
            settings.Get(relay) is { } fingerprint ? texts.Say("exit.oneRelay", HomeText.ShortFingerprint(fingerprint))
            : settings.Get(country) is { } code ? texts.Language.CountryName(code)
            : null;
    }

    private static bool HasBridgeFailed(HomeCase home) =>
        home.Failure?.Main.Code is ReasonCode.NothingAnswered or ReasonCode.NoConnectionToBridge or ReasonCode.HandshakeNotFinished && !home.WasOnlyDirect;
}
