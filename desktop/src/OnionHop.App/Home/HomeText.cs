using OnionHop.App.Languages;
using OnionHop.App.Shell;
using OnionHop.Core.Connecting;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;

namespace OnionHop.App.Home;

/// <summary>
/// Everything that Home shows for one state of the connection. It only ever says what the connection reports and never
/// guesses (#73). The view draws it and decides nothing.
/// </summary>
internal static class HomeText
{
    private const int LettersOfFingerprint = 8;

    public static HomeUi From(Snapshot now, AppSettings settings, Texts texts, HomeFacts facts)
    {
        var home = new HomeCase(now, settings, facts);
        var (headline, sentence) = WordsOf(home, texts);
        return new HomeUi(
            headline,
            sentence,
            IsWarm: home.IsAway || home.HasNoInternet || home.AsksFirst || home.Failure is not null || home.IsUnsure,
            StartView.Of(now),
            HomeRoute.Of(home, texts),
            HomeButtons.Of(home, texts),
            HomeRoute.NoteOf(home, texts),
            HomeStrips.Of(home, texts),
            HomePicks.Mode(home, texts),
            HomePicks.Exit(home, texts),
            HomePicks.Way(home, texts),
            HomePicks.Protection(home, texts),
            HomeAddress.Of(home, texts),
            home.IsOn ? [.. now.Ports?.Shared.Select(place => new CopyLine(texts.Say("protect.shareAddress", place), $"{place}")) ?? []] : []);
    }

    /// <summary>Where a browser finds Tor.</summary>
    public static string PlaceOfPort(int port) => $"127.0.0.1:{port}";

    /// <summary>Nobody reads 40 letters, and the first ones are enough to know one's own relay again.</summary>
    public static string ShortFingerprint(string fingerprint) => fingerprint[..Math.Min(LettersOfFingerprint, fingerprint.Length)];

    /// <summary>The end of the keys "reason." and "explain.".</summary>
    public static string NameOf(ReasonCode code) => $"{char.ToLowerInvariant($"{code}"[0])}{$"{code}"[1..]}";

    private static (string Headline, string Sentence) WordsOf(HomeCase home, Texts texts) => home.State switch
    {
        _ when home.AsksFirst => (texts["home.closedHead"], texts["home.closedText"]),
        ConnectionState.Connected when home.IsTunnelAway => (texts["home.noTunnelHead"], texts["home.noTunnelText"]),
        ConnectionState.Connected when home.IsUnsure => (texts["home.unsureHead"], Joined(texts[home.Facts.IsTunnelBack ? "home.tunnelBack" : "home.unsureText"], WhatIsOdd(home, most: 1, texts))),
        ConnectionState.Connected => (WhatIsProtected(home, texts), WhatFollows(home, texts)),
        ConnectionState.NeedsPermission => home.Facts.System switch
        {
            SystemKind.Windows => (texts["home.yesHead"], texts["home.yesText"]),
            SystemKind.MacOS => (texts["home.macAsks"], texts["home.whyAsks"]),
            _ => (texts["home.linuxAsks"], texts["home.whyAsks"]),
        },
        ConnectionState.Preparing(var step) => (texts[StepKey(step)], texts["home.slow"]),
        ConnectionState.Connecting(var attempt, _) => (texts.Say("home.step", texts[StageKey(attempt.Percent)], texts.Language.Percent(attempt.Percent)), texts["home.slow"]),
        ConnectionState.Checking => (texts["home.building"], texts["home.checking"]),
        ConnectionState.Reconnecting => (WhatIsOffline(home, texts), WhyItWaits(home, texts)),
        ConnectionState.NoInternet => (texts["home.noInternetHead"], Joined(texts["home.noInternetText"], home.HasBlock ? texts["home.signIn"] : home.HasTunnel || home.Now.SystemProxyOn ? texts["home.signInOff"] : "")),
        ConnectionState.Disconnecting => (texts["home.undoing"], ""),
        ConnectionState.Failed failed => WhyItFailed(home, failed.Report, texts),
        _ when home.IsAllBlocked => (texts["home.blockedHead"], Joined(texts["home.blockedText"], WhatWasOpen(home, texts))),
        _ when home.IsBlocked => (texts["home.appsBlockedHead"], Joined(texts["home.appsBlockedText"], WhatWasOpen(home, texts))),
        _ when home.HasHole => (texts["home.offHead"], texts["home.hole"]),
        _ when home.Now.CleanUpNeeded => (texts["home.cleanUpHead"], WhatIsLeft(home, texts)),
        _ when home.IsTorOnly => (texts["home.torOnlyHead"], texts["home.torOnlyText"]),
        _ => (texts["home.offHead"], texts[home.Now.TorOnly == TorOnlyState.Damaged ? "home.torOnlyOpen" : "home.offText"]),
    };

    private static string WhatIsProtected(HomeCase home, Texts texts) => home.Covered switch
    {
        Covered.Ports => texts["home.onPort"],
        Covered.Browser => texts["home.onBrowser"],
        Covered.Apps => texts.Count("home.onApps", home.AppsThroughTor),
        _ when home.HasDirectApps => texts["home.onMost"],
        _ when home.HasDirectSites => texts["home.onMostSites"],

        // Some programs get past a tunnel, and only the block stops them.
        _ when !home.Now.TrafficBlocked => texts["home.onTunnel"],
        _ => texts["home.onComputer"],
    };

    private static string WhatFollows(HomeCase home, Texts texts) => home switch
    {
        { Facts.News: RouteNews.Taken } => texts["home.newRoute"],
        { Facts.News: RouteNews.TooSoon } => texts["home.tooSoon"],
        { Facts.News: RouteNews.Refused } => texts["home.oldRoute"],
        { HasHole: true } => texts["home.hole"],
        { Facts.NotTaken: { } why } => texts.Say("home.notTaken", WhyNotTaken(home, why, texts)),
        { IsProxyMissing: true } => texts.Say(WhyNoProxy(home.Now.Notices), PlaceOfPort(home.Now.Ports?.Socks ?? home.Settings.Get(SettingsRegistry.SocksPort))),
        _ when WhatIsOdd(home, most: 2, texts) is { Length: > 0 } odd => odd,
        { Covered: Covered.Apps, AppsThroughTor: 0 } => texts["home.chooseApps"],
        { HidesRelays: true } => texts["home.otherIsSeen"],
        _ => texts["home.exitIsSeen"],
    };

    /// <summary>What is not as it was asked for although the connection stands. There is room for two, the worst one first.</summary>
    private static string WhatIsOdd(HomeCase home, int most, Texts texts)
    {
        (bool IsSo, string Key)[] all =
        [
            (home.Now.Notices.HasFlag(ConnectionNotices.WereOutside), "home.wereOutside"),
            (home.Now.Notices.HasFlag(ConnectionNotices.BlockWasDamaged), "home.wasOpen"),
            (home.Now.TorOnly == TorOnlyState.Damaged, "home.torOnlyOpen"),
            (home.Now.Notices.HasFlag(ConnectionNotices.ForeignProxy), "home.foreignProxy"),
            (home.Now.Notices.HasFlag(ConnectionNotices.OtherExit), "home.otherExit"),
            (home.IsInTunnel && home.LacksLists, "home.listsLater"),
            (home.Now.Notices.HasFlag(ConnectionNotices.NoIpv6InTunnel), "home.onlyOldIp"),
            (home.IsInTunnel && home.IsTorOnly, "home.torOnlyAll"),
        ];
        return string.Join(' ', all.Where(one => one.IsSo).Take(most).Select(one => texts[one.Key]));
    }

    /// <summary>The helper has mended the block at once, but until then nobody knows what got out.</summary>
    private static string WhatWasOpen(HomeCase home, Texts texts) => home.Now.Notices.HasFlag(ConnectionNotices.BlockWasDamaged) ? texts["home.wasOpen"] : "";

    /// <summary>Another setting can have been changed since, so what this version cannot do is called by its name.</summary>
    public static string WhyNotTaken(HomeCase home, ReasonCode why, Texts texts) => why switch
    {
        ReasonCode.NotInThisVersion => texts.Say("home.later", HomePicks.NameOf(home.Settings.Get(SettingsRegistry.Coverage), texts)),
        _ => ReasonIn(home, why, texts).Headline,
    };

    private static string WhyNoProxy(ConnectionNotices notices) =>
        notices.HasFlag(ConnectionNotices.SystemProxyTakenAway) ? "home.proxyTaken" : notices.HasFlag(ConnectionNotices.NoDesktop) ? "home.noDesktop" : "home.proxyIsNotSet";

    private static string StepKey(PrepareStep step) => step switch
    {
        PrepareStep.Files => "home.files",
        PrepareStep.Network => "home.network",
        _ => "home.bridges",
    };

    private static string StageKey(int percent) => percent switch
    {
        < 2 => "home.starting",
        < 15 => "home.looking",
        < 75 => "home.loading",
        _ => "home.building",
    };

    private static string WhatIsOffline(HomeCase home, Texts texts) => texts[home.Covered switch
    {
        Covered.Ports => "home.awayApps",
        Covered.Browser => "home.awayBrowser",
        Covered.Computer when home is { IsBlocked: true, PastTor: PastTor.Nothing } => "home.awayComputer",
        _ when home is { IsBlocked: false, HasTunnel: false, IsTorOnly: false } => "home.awayOpen",
        _ when home is { IsBlocked: false, Now.Tunnel: TunnelCarrying.NotSure } => "home.unsureHead",
        Covered.Computer when home.PastTor == PastTor.Nothing => "home.awayOffline",
        _ => "home.awayApps",
    }];

    private static string WhyItWaits(HomeCase home, Texts texts)
    {
        var minutes = home.Facts.LostSince is { } since ? (int)(home.Facts.Now - since).TotalMinutes : 0;
        return Joined(minutes < 1 ? texts["home.lost"] : Joined(texts.Count("home.silent", minutes), texts["home.keepsTrying"]), home.HasHole ? texts["home.hole"] : "");
    }

    private static (string Headline, string Sentence) WhyItFailed(HomeCase home, FailureReport report, Texts texts)
    {
        var (headline, sentence) = ReasonIn(home, report.Main.Code, texts);
        var follows = home.HasHole ? texts["home.hole"]
            : home.IsBlocked ? Joined(texts[home.IsAllBlocked ? "home.allBlocked" : "home.appsOffline"], WhatWasOpen(home, texts))
            : home.IsTorOnly ? texts["home.torOnlyText"]
            : home.HasNoInternet ? texts[StateWord.HadBeenConnected(home.Now, report) ? "home.nothingMore" : "home.nothing"]
            : "";
        return (headline, Joined(home.HasLeftovers ? WhatIsLeft(home, texts) : sentence, follows));
    }

    private static string WhatIsLeft(HomeCase home, Texts texts) => texts[home.Now switch
    {
        { HasOldVersionLeft: true } => "home.oldVersionLeft",
        { RepairNeeded: true } => "explain.notUndone",
        _ => "home.cleanUpText",
    }];

    /// <summary>What was wrong, and what follows from it.</summary>
    public static (string Headline, string Sentence) ReasonIn(HomeCase home, ReasonCode code, Texts texts)
    {
        var settings = home.Settings;
        return code switch
        {
            ReasonCode.NothingAnswered or ReasonCode.NoConnectionToBridge or ReasonCode.HandshakeNotFinished when home.WasOnlyDirect => Both($"{NameOf(code)}Direct"),
            ReasonCode.DownloadStalled => Both(NameOf(code), texts.Language.Percent(home.Now.Attempts.LastOrDefault()?.Percent ?? 0)),
            ReasonCode.CountryHasNoExit => Both(NameOf(code), CountryOr(settings.Get(SettingsRegistry.ExitCountry), "route.anyCountry")),
            ReasonCode.PinnedExitUnavailable => Both(NameOf(code), ShortFingerprint(settings.Get(SettingsRegistry.ExitRelay) ?? "")),
            ReasonCode.PinnedFirstRelayUnavailable => settings.Get(SettingsRegistry.EntryRelay) is { } relay
                ? Both(NameOf(code), ShortFingerprint(relay))
                : Both($"{NameOf(code)}Country", CountryOr(settings.Get(SettingsRegistry.EntryCountry), "route.anyCountry")),
            // Before the first try only the settings can be wrong.
            ReasonCode.UpstreamProxyFailed when home.Now.Attempts.IsEmpty || settings.Get(SettingsRegistry.UpstreamAddress) is null =>
                (texts["reason.proxySettings"], texts[settings.Get(SettingsRegistry.UpstreamAddress) is not null && settings.Get(SettingsRegistry.UpstreamType) == UpstreamProxyType.Https
                    && settings.Get(SettingsRegistry.Bridges) is BridgeUse.Snowflake or BridgeUse.Own ? "explain.proxyAndSnowflake" : "explain.proxySettings"]),
            ReasonCode.UpstreamProxyFailed => Both(NameOf(code), $"{settings.Get(SettingsRegistry.UpstreamAddress)!.Host}:{settings.Get(SettingsRegistry.UpstreamAddress)!.Port}"),
            ReasonCode.PortBusy => Both(NameOf(code), settings.Get(SettingsRegistry.SocksPort)),
            ReasonCode.NoFirewallTool => Both(NameOf(code), texts["protect.block"]),
            _ => Both(NameOf(code)),
        };

        string CountryOr(string? country, string key) => country is null ? texts[key] : texts.Language.CountryName(country);

        (string, string) Both(string name, params ReadOnlySpan<object> values) => (texts.Say($"reason.{name}", values), texts.Say($"explain.{name}", values));
    }

    private static string Joined(string first, string second) => second.Length == 0 ? first : $"{first} {second}";
}
