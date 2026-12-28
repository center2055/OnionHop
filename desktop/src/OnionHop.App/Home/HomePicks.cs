using System.Collections.Immutable;
using OnionHop.App.Controls;
using OnionHop.App.Languages;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;

namespace OnionHop.App.Home;

/// <summary>The three choices of Home and the switch below them, with what each means or does right now.</summary>
internal static class HomePicks
{
    public static HomePick Mode(HomeCase home, Texts texts)
    {
        var mode = home.Settings.Get(SettingsRegistry.Coverage);
        if (mode != home.Mode) return new HomePick(NameOf(mode, texts), texts.Say("exit.now", NameOf(home.Mode, texts)), IsLive: true);
        return new HomePick(NameOf(mode, texts), HintOf(mode, home.Settings, texts));
    }

    /// <summary>What the choice means, and whether it needs admin rights.</summary>
    public static string HintOf(CoverageMode mode, AppSettings settings, Texts texts) => mode switch
    {
        CoverageMode.Apps => texts.Count("mode.appsHint", settings.Get(SettingsRegistry.Apps).Count(rule => rule.Path == TrafficPath.Tor)),
        CoverageMode.Computer => texts["mode.computerHint"],
        _ => texts["mode.browserHint"],
    };

    public static HomePick Exit(HomeCase home, Texts texts)
    {
        var (relay, country) = (home.Settings.Get(SettingsRegistry.ExitRelay), home.Settings.Get(SettingsRegistry.ExitCountry));
        var name = relay is not null ? texts.Say("exit.oneRelay", HomeText.ShortFingerprint(relay)) : country is not null ? texts.Language.CountryName(country) : texts["exit.auto"];
        var now = home is { State: ConnectionState.Connected connected, HidesRelays: false } ? home.Now.Route.Exit?.Country ?? connected.Exit?.Country : null;
        if (now is not null) return new HomePick(name, texts.Say("exit.now", texts.Language.CountryName(now)), IsLive: true);

        // Without a connection websites see the country of the user, and a relay is no country.
        var isSeen = relay is null && home.State is ConnectionState.Connected;
        return new HomePick(name, texts[relay is null && country is null ? "exit.autoHint" : isSeen ? "exit.hint" : "exit.later"]);
    }

    public static HomePick Way(HomeCase home, Texts texts)
    {
        var use = home.Settings.Get(SettingsRegistry.Bridges);
        var name = NameOf(use, texts);
        if (home.Way is { } way)
        {
            var isDirect = way.Transport == Transport.Direct;
            var key = home.IsOn ? isDirect ? "way.nowDirect" : "way.now" : isDirect ? "way.triesDirect" : "way.tries";
            return new HomePick(name, texts.Say(key, BridgeKinds.NameOf(way.Transport, texts)), IsLive: true);
        }

        return new HomePick(name, HintOf(use, texts));
    }

    public static string HintOf(BridgeUse use, Texts texts) => texts[use switch
    {
        BridgeUse.Automatic => "way.autoHint",
        BridgeUse.Always => "way.alwaysHint",
        BridgeUse.Never => "way.neverHint",
        BridgeUse.Own => "way.ownHint",
        _ => "way.kindHint",
    }];

    /// <summary>With the browser alone it is the proxy, because only a tunnel can block.</summary>
    public static HomeSwitch Protection(HomeCase home, Texts texts)
    {
        var settings = home.Settings;

        // The sentence above speaks of the block then, so its switch has to be here.
        var mode = home.Facts.NotTaken == ReasonCode.NoFirewallTool ? settings.Get(SettingsRegistry.Coverage) : home.Mode;
        if (mode == CoverageMode.Browser)
        {
            var place = HomeText.PlaceOfPort(settings.Get(SettingsRegistry.SocksPort));
            return home.Facts.HasSystemProxy
                ? new HomeSwitch(IsBlock: false, texts["protect.proxy"], texts.Say("protect.proxyHint", place), settings.Get(SettingsRegistry.ProxyScope) != ProxyScope.Local)
                : new HomeSwitch(IsBlock: false, texts["protect.proxy"], texts.Say("protect.proxyMissing", place), IsOn: false, CanChange: false);
        }

        // Only Windows knows from which program a connection comes when it decides whether to block it.
        if (mode == CoverageMode.Apps && home.Facts.System != SystemKind.Windows) return new HomeSwitch(IsBlock: true, texts["protect.block"], texts["protect.blockNot"], IsOn: false, CanChange: false);

        var isOn = settings.Get(SettingsRegistry.Block);
        return new HomeSwitch(IsBlock: true, texts["protect.block"], BlockHint(isOn, mode, texts), isOn);
    }

    public static string BlockHint(bool isOn, CoverageMode mode, Texts texts) => texts[!isOn ? "protect.blockOff" : mode == CoverageMode.Apps ? "protect.blockApps" : "protect.blockHint"];

    public static ImmutableArray<Choice> Modes(Texts texts) =>
    [
        new(CoverageMode.Browser, NameOf(CoverageMode.Browser, texts), texts["mode.browserLong"]),
        new(CoverageMode.Apps, NameOf(CoverageMode.Apps, texts), texts["mode.appsLong"]),
        new(CoverageMode.Computer, NameOf(CoverageMode.Computer, texts), texts["mode.computerLong"]),
    ];

    /// <summary>The kinds of bridges stand below this list, so the last line only opens them.</summary>
    /// <param name="use">What is chosen.</param>
    /// <param name="kind">The kind that this list stands for, chosen or not.</param>
    /// <param name="texts">The words.</param>
    public static ImmutableArray<Choice> Ways(BridgeUse use, BridgeUse kind, Texts texts) =>
    [
        new(BridgeUse.Automatic, texts["way.auto"], texts["way.autoLong"]),
        new(BridgeUse.Always, texts["way.always"], texts["way.alwaysLong"]),
        new(BridgeUse.Own, texts["way.own"], texts["way.ownLong"]),
        new(BridgeUse.Never, texts["way.never"], texts["way.neverLong"]),
        new(kind, texts["way.onlyKind"], use == kind ? BridgeKinds.TipOf(BridgeKinds.KindOf(kind), texts) : null),
    ];

    public static ImmutableArray<Choice> Kinds(Texts texts) =>
        [.. BridgeKinds.Uses.Select(use => new Choice(use, BridgeKinds.NameOf(BridgeKinds.KindOf(use)!.Value, texts)))];

    /// <summary>Automatic first, then the countries by their names. Only countries that have exits.</summary>
    public static ImmutableArray<Choice> Exits(IReadOnlyDictionary<string, int> known, string search, Texts texts)
    {
        var language = texts.Language;
        var countries = known.Where(country => country.Value > 0)
            .Select(country => (Code: country.Key, Name: language.CountryName(country.Key), Exits: country.Value))
            .Where(country => Countries.Fits(country.Name, search))
            .OrderBy(country => country.Name, language.Order)
            .Select(country => new Choice(country.Code, country.Name, Aside: language.Number(country.Exits)));
        return search.Trim().Length > 0 ? [.. countries] : [new Choice("", texts["exit.auto"], texts["exit.autoLong"]), .. countries];
    }

    public static string NameOf(BridgeUse use, Texts texts) => use switch
    {
        BridgeUse.Automatic => texts["way.auto"],
        BridgeUse.Always => texts["way.always"],
        BridgeUse.Never => texts["way.never"],
        BridgeUse.Own => texts["way.own"],
        _ => texts.Say("way.kind", BridgeKinds.NameOf(BridgeKinds.KindOf(use)!.Value, texts)),
    };

    public static string NameOf(CoverageMode mode, Texts texts) => texts[mode switch
    {
        CoverageMode.Apps => "mode.apps",
        CoverageMode.Computer => "mode.computer",
        _ => "mode.browser",
    }];
}
