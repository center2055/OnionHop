using System.Collections.Immutable;
using OnionHop.App.Controls;
using OnionHop.App.Languages;
using OnionHop.App.Shell;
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
        var boxes = home.State is ConnectionState.Connected connected ? RealRelays(home.Now.Route, connected, texts) : ChosenRelays(home, texts);
        var (next, broken) = (NextOf(home), BrokenAt(home));
        if (home.HidesRelays)
        {
            boxes = [boxes[0] with { Label = texts["route.tor"], Value = home.IsOn ? texts["route.hidden"] : boxes[0].Value, Tip = texts["route.hiddenTip"], IsPlan = !home.IsOn }];
            (next, broken) = (Math.Min(next, First), Math.Min(broken, First));
        }

        return new RelayRoute(
            [.. boxes.Select(box => box.Place == broken ? box with { Value = texts["route.here"], IsPlan = false, IsWarm = true } : box with { IsNext = box.Place == next })],
            IsCertain: home is { IsOn: true, IsUnsure: false } && StateWord.LeadsSomething(home.Now));
    }

    /// <summary>Who goes past Tor. While nothing runs, and when the whole computer has lost Tor, the headline says it.</summary>
    public static string NoteOf(HomeCase home, Texts texts)
    {
        var note = WhatGoesPast(home, texts);
        if (!home.IsOn && !home.IsAway) return note;
        if (home.HasUnusedSites && !home.IsInTunnel) return $"{note} {texts["note.sitesUnused"]}";

        // Whoever was outside later hears the same advice in the sentence.
        return home.HasTunnel && home.Now.Notices.HasFlag(ConnectionNotices.OldConnections) && !home.Now.Notices.HasFlag(ConnectionNotices.WereOutside)
            ? $"{note} {texts["note.oldApps"]}".TrimStart()
            : note;
    }

    private static string WhatGoesPast(HomeCase home, Texts texts) => home switch
    {
        // The sentence says that nobody knows it.
        { HasHole: true, IsOn: false } => "",
        { State: ConnectionState.Off, IsBlocked: false } or { HasNoInternet: true } => "",
        { PastTor: PastTor.Nothing, IsAllBlocked: true } => texts[home.IsWorking ? "note.blockedUntil" : "note.blocked"],

        // Only a tunnel or the block keeps back the names that Windows looks up, so this may not say that nothing leaves.
        { IsTorOnly: true, HasTunnel: false } => texts["note.torOnly"],
        { IsTorOnly: true } => texts["note.blocked"],
        { PastTor: PastTor.Nothing } => home is { IsWorking: true, Now.Tunnel: TunnelCarrying.Yes } ? texts["note.blocked"] : "",
        { PastTor: PastTor.LeftOut } => texts[!home.HasDirectApps ? "note.someSites" : home.HasDirectSites ? "note.someAndSites" : "note.some"],
        { LacksNames: true } => texts["note.noNames"],
        { PastTor: PastTor.Others, Covered: Covered.Ports } => texts["note.rest"],
        { PastTor: PastTor.Others } => texts[home.HasDirectSites && (home.IsOn || home.HasTunnel) ? "note.othersAndSites" : "note.others"],
        _ => texts[home.IsWorking ? "note.until" : "note.all"],
    };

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

    private static ImmutableArray<RelayBox> RealRelays(RouteInfo route, ConnectionState.Connected connected, Texts texts)
    {
        var kind = connected.Way.Transport;
        var first = kind == Transport.Direct
            ? Relay(First, texts["route.first"], route.First, null, canChoose: true)
            : new RelayBox(First, texts["route.bridge"], BridgeKinds.NameOf(kind, texts), BridgeKinds.TipOf(kind, texts), CanChoose: true);
        return
        [
            first,
            Relay(Middle, texts["route.middle"], route.Middle, null, canChoose: false) with { Tip = texts["route.middleTip"] },
            Relay(Exit, texts["route.exit"], route.Exit, connected.Exit?.Country, canChoose: true),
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
