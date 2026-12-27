using System.Collections.Immutable;
using OnionHop.App.Controls;
using OnionHop.App.Languages;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;
using Stop = OnionHop.App.Controls.RouteStop;

namespace OnionHop.App.Home;

/// <summary>
/// The line from this computer to the internet. Relays stand there only if Tor has told them. Before that the stops show
/// what the user has chosen, and nothing invented.
/// </summary>
internal static class HomeRoute
{
    public static RouteView Of(HomeCase home, Texts texts) => new(DrawingOf(home), StopsOf(home, texts), NoteOf(home, texts));

    /// <summary>What usually stands below a stop, for the size of the letters. A country with a very long name is no reason to make all others small.</summary>
    public static IReadOnlyList<string> UsualValues(Texts texts) =>
    [
        texts["mode.browser"], texts["mode.computer"], texts["route.byHand"], texts["route.automatic"], texts["route.anyBridge"], texts["route.ownBridges"],
        texts["route.torChooses"], texts["route.anyCountry"], texts["route.here"], "WebTunnel", "Snowflake",
        .. Frequent.Select(texts.Language.CountryName),
    ];

    /// <summary>Most relays stand in these countries.</summary>
    private static readonly ImmutableArray<string> Frequent = ["NL", "DE", "FR", "AT", "CH", "SE", "US", "NO", "FI"];

    private static RouteDrawing DrawingOf(HomeCase home)
    {
        var tone = home.IsAway ? RouteTone.Trouble : home is { IsOn: true, IsUnsure: false } ? RouteTone.Protected : RouteTone.Working;
        return new RouteDrawing(ReachedBy(home), tone, home.BrokenAt, home.IsShut, home.HasDirectTraffic, home.HidesRelays);
    }

    private static double ReachedBy(HomeCase home) => home.State switch
    {
        ConnectionState.Connected when !home.IsUnsure => RouteDrawing.Everything,
        ConnectionState.Connected or ConnectionState.Checking => 3.45,
        ConnectionState.Preparing => 0.12,
        ConnectionState.Connecting connecting => PlaceOf(connecting.Now.Percent),
        ConnectionState.Reconnecting { Now: { } attempt } => PlaceOf(attempt.Percent),
        _ => 0,
    };

    /// <summary>Up to 15 percent Tor looks for the first relay, then it loads the list of all relays, and from 75 on it builds the route.</summary>
    private static double PlaceOf(int percent) => percent switch
    {
        <= 0 => 0,
        < 15 => Math.Max(0.25, percent / 15.0),
        < 75 => 1 + ((percent - 15) / 60.0),
        _ => 2 + ((percent - 75) / 25.0),
    };

    private static ImmutableArray<Stop> StopsOf(HomeCase home, Texts texts)
    {
        var computer = new Stop(0, texts["route.computer"], WhatUsesTor(home, texts), CanChoose: true, IsPlan: !home.IsOn);
        ImmutableArray<Stop> relays = home.IsOn ? RealRelays(home, texts) : ChosenRelays(home, texts);
        if (home.HidesRelays)
        {
            relays = [relays[0] with { Label = texts["route.tor"], Value = home.IsOn ? texts["route.hidden"] : relays[0].Value, Tip = texts["route.hiddenTip"], IsPlan = !home.IsOn, Width = 3 }];
        }

        ImmutableArray<Stop> stops = [computer, .. relays, Internet(home, texts)];
        if (home.BrokenAt is { } broken) stops = [.. stops.Select(stop => stop.Place == broken ? stop with { Value = texts["route.here"], IsPlan = false, IsWarm = true } : stop)];
        return [.. stops.Select(stop => stop with { Tip = stop.Tip ?? stop.Value })];
    }

    private static string WhatUsesTor(HomeCase home, Texts texts) => home.Covered switch
    {
        Covered.Ports => texts["route.byHand"],
        Covered.Browser => texts["mode.browser"],
        Covered.Apps => texts.Count("route.apps", home.AppsThroughTor),
        _ => texts["mode.computer"],
    };

    private static ImmutableArray<Stop> RealRelays(HomeCase home, Texts texts)
    {
        var (route, exit) = (home.Now.Route, (home.State as ConnectionState.Connected)?.Exit);
        var kind = home.Way?.Transport;
        var first = route.FirstIsBridge || kind is not (null or Transport.Direct)
            ? new Stop(1, texts["route.bridge"], BridgeKinds.NameOf(kind ?? Transport.Plain, texts), BridgeKinds.TipOf(kind, texts), CanChoose: true)
            : Relay(1, texts["route.first"], route.First, null, canChoose: true);
        return
        [
            first,
            Relay(2, texts["route.middle"], route.Middle, null, canChoose: false) with { Tip = texts["route.middleTip"] },
            Relay(3, texts["route.exit"], route.Exit, exit?.Country, canChoose: true),
        ];

        Stop Relay(int place, string label, RelayHop? hop, string? otherCountry, bool canChoose) => (hop?.Country ?? otherCountry) is { } country
            ? new Stop(place, label, texts.Language.CountryName(country), Joined(hop?.Name, texts["route.estimate"]), canChoose)
            : new Stop(place, label, hop?.Name ?? texts["route.unknown"], CanChoose: canChoose, IsPlan: hop is null);

        string Joined(string? name, string estimate) => name is null ? estimate : $"{texts.Language.Isolated(name)}. {estimate}";
    }

    private static ImmutableArray<Stop> ChosenRelays(HomeCase home, Texts texts)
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
            new Stop(1, texts[isBridge ? "route.bridge" : "route.first"], value, BridgeKinds.TipOf(kind, texts), CanChoose: true, IsPlan: !isTried),
            new Stop(2, texts["route.middle"], texts["route.torChooses"], texts["route.middleTip"], IsPlan: true),
            new Stop(3, texts["route.exit"], Chosen(SettingsRegistry.ExitRelay, SettingsRegistry.ExitCountry) ?? texts["route.anyCountry"], CanChoose: true, IsPlan: true),
        ];

        string? Chosen(Setting<string?> relay, Setting<string?> country) =>
            settings.Get(relay) is { } fingerprint ? texts.Say("exit.oneRelay", HomeText.ShortFingerprint(fingerprint))
            : settings.Get(country) is { } code ? texts.Language.CountryName(code)
            : null;
    }

    private static bool HasBridgeFailed(HomeCase home) =>
        home.Failure?.Main.Code is ReasonCode.NothingAnswered or ReasonCode.NoConnectionToBridge or ReasonCode.HandshakeNotFinished && !home.WasOnlyDirect;

    private static Stop Internet(HomeCase home, Texts texts)
    {
        var (value, isWarm) = home switch
        {
            { IsUnsure: true } => ("", false),
            { IsOn: true, HidesRelays: true } => (texts["route.seesOther"], false),
            { IsOn: true } => (texts["route.seesExit"], false),
            { HasNoInternet: true } => (texts["route.noConnection"], true),
            { IsAllBlocked: true } => (texts["route.shut"], true),
            { IsAway: true } or { IsBlocked: true } => (texts["route.waits"], true),
            _ => (texts["route.seesYou"], false),
        };
        return new Stop(4, texts["route.internet"], value, IsWarm: isWarm);
    }

    /// <summary>Beside the thin line: who goes past Tor.</summary>
    private static string NoteOf(HomeCase home, Texts texts)
    {
        var (blocked, all) = (home.IsBlocked, home.IsAllBlocked);
        var others = home.Covered == Covered.Ports ? texts["note.rest"] : texts["note.others"];
        var some = home is { HasDirectApps: false, HasDirectSites: true } ? texts["note.someSites"] : texts["note.some"];
        return home switch
        {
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
}
