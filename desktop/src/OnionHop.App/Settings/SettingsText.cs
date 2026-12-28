using System.Collections.Immutable;
using OnionHop.App.Home;
using OnionHop.App.Languages;
using OnionHop.Core.Connecting;
using OnionHop.Core.Net;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;

namespace OnionHop.App.Settings;

/// <summary>Turns the settings into what a row says.</summary>
internal static class SettingsText
{
    public static RowUi Of(SettingsRow row, AppSettings settings, SettingsFacts facts, Texts texts)
    {
        var whyNot = RowReasons.WhyNot(row.Id, settings, facts, texts);
        var choices = RowChoices.Of(row.Id, settings, facts, texts);
        return new RowUi(texts[row.Title], Sentences(HintOf(row, settings, facts, texts), whyNot is null ? CountsWhen(row, facts, texts) : null), ValueOf(row, settings, facts, texts))
        {
            WhyNot = whyNot,
            Problem = ProblemOf(row.Id, settings, facts, texts),
            BackTo = RowValues.IsChanged(row, settings) ? texts.Say("settings.backTo", WordsOf(row, settings.WithDefault(row.Setting!), facts, texts)) : null,
            Placeholder = PlaceholderOf(row.Id, settings, texts),
            IsThere = IsThere(row.Id, settings, facts),
            Choices = choices,
            Addresses = row.Id == RowId.Addresses ? AddressesOf(facts.Connection.Ports, texts) : [],
        };
    }

    /// <summary>What is chosen, in the words of the row.</summary>
    public static string WordsOf(SettingsRow row, AppSettings settings, SettingsFacts facts, Texts texts)
    {
        var value = RowValues.Read(row, settings, facts.Usual);
        return row.Kind switch
        {
            RowKind.Switch => texts[value == RowValues.On ? "settings.on" : "settings.off"],
            RowKind.List or RowKind.Segments => RowChoices.Of(row.Id, settings, facts, texts).FirstOrDefault(choice => Equals(choice.Value, value))?.Text ?? value,
            _ when value.Length > 0 => value,
            _ => row.Id == RowId.UpstreamAddress ? texts["settings.noProxy"] : PlaceholderOf(row.Id, settings, texts) ?? "",
        };
    }

    /// <summary>What stands beside the button that sets everything back: what stays, and what the user would feel.</summary>
    public static string AboutRestoring(AppSettings now, AppSettings restored, SettingsFacts facts, Texts texts)
    {
        // Whoever has chosen these can have a reason not to be seen with Tor.
        var avoidsTor = now.Get(SettingsRegistry.Bridges) is not (BridgeUse.Automatic or BridgeUse.Never) || now.Get(SettingsRegistry.UpstreamType) != UpstreamProxyType.None;
        return Sentences(
            texts["settings.restoreHint"],
            TorOnlyStays(facts, texts),
            avoidsTor ? texts.Say("settings.restoreDirect", texts["way.title"], texts["settings.upstream"]) : null,
            Reconnects(now, restored, facts, texts) ? texts["settings.reconnects"] : null)!;
    }

    /// <summary>For many changes at once. One that counts neither before nor after them does not matter.</summary>
    public static bool Reconnects(AppSettings before, AppSettings after, SettingsFacts facts, Texts texts)
    {
        return facts.Connection.IsOn && SettingsTable.Rows.Any(row =>
            row is { Counts: Counts.ReconnectsTor, Setting: { } setting } && before.TextOf(setting) != after.TextOf(setting) && (Has(row.Id, before) || Has(row.Id, after)));

        bool Has(RowId row, AppSettings settings) => IsThere(row, settings, facts) && RowReasons.WhyNot(row, settings, facts, texts) is null;
    }

    /// <summary>For whoever thinks that everything is as at the beginning now. Null: it is off, so nothing stays.</summary>
    public static string? TorOnlyStays(SettingsFacts facts, Texts texts) => facts.Connection.TorOnly == TorOnlyState.Off ? null : texts["settings.torOnlyStaysOn"];

    private static string ValueOf(SettingsRow row, AppSettings settings, SettingsFacts facts, Texts texts) => row.Id switch
    {
        RowId.OwnBridges => facts.OwnBridges == 0 ? texts["settings.none"] : texts.Language.Number(facts.OwnBridges),
        RowId.AppRules => texts.Count("apps.rules", settings.Get(SettingsRegistry.Apps).Length),
        RowId.SiteRules => texts.Count("apps.rules", settings.Get(SettingsRegistry.Sites).Length),
        RowId.TorOnly => facts.TorOnlyAsked ?? facts.Connection.TorOnly != TorOnlyState.Off ? RowValues.On : RowValues.Off,
        _ => RowValues.Read(row, settings, facts.Usual),
    };

    private static string? HintOf(SettingsRow row, AppSettings settings, SettingsFacts facts, Texts texts)
    {
        var place = HomeText.PlaceOfPort(settings.Get(SettingsRegistry.SocksPort));
        return row.Id switch
        {
            RowId.Coverage when settings.Get(SettingsRegistry.Coverage) == CoverageMode.Apps => Sentences(HomePicks.HintOf(CoverageMode.Apps, settings, texts), texts["settings.needsRights"]),
            RowId.Coverage => HomePicks.HintOf(settings.Get(SettingsRegistry.Coverage), settings, texts),
            RowId.Bridges => HomePicks.HintOf(settings.Get(SettingsRegistry.Bridges), texts),
            RowId.ExitCountry => texts[settings.Get(SettingsRegistry.ExitCountry) is null && settings.Get(SettingsRegistry.ExitRelay) is null ? "exit.autoHint" : "exit.hint"],
            RowId.SystemProxy => texts.Say(row.Hint!, place),
            RowId.Block => HomePicks.BlockHint(settings.Get(SettingsRegistry.Block), settings.Get(SettingsRegistry.Coverage), texts),
            RowId.TorOnly => facts.TorOnlyAsked is null ? Sentences(texts[row.Hint!], texts["settings.torOnlyNames"]) : texts["settings.torOnlyAsks"],
            RowId.ShareLan when settings.Get(SettingsRegistry.ShareLan) && facts.Connection.Ports is null => Sentences(texts[row.Hint!], texts["settings.shareLater"]),
            RowId.Engine => texts[settings.Get(SettingsRegistry.Engine) == TorEngineKind.Classic ? "settings.classicTorHint" : "settings.artiHopHint"],
            RowId.Fronts when settings.Get(SettingsRegistry.AmpCache) => Sentences(texts[row.Hint!], texts["settings.ampFront"]),
            RowId.HttpPort when facts.Connection.Ports is { } ports && ports.Http != settings.Get(SettingsRegistry.HttpPort) => ports.Http is { } other ? texts.Say("settings.httpMoved", $"{other}") : texts["settings.httpNone"],

            RowId.MyCountryDirect => settings.Get(SettingsRegistry.BridgeCountry) is { } country ? texts.Say("apps.countryHint", texts.Language.CountryName(country)) : texts["apps.countryNone"],

            // Tor would have to be reached through the proxy, and Snowflake cannot.
            RowId.UpstreamType when settings.Get(SettingsRegistry.UpstreamType) == UpstreamProxyType.Https && settings.Get(SettingsRegistry.Bridges) != BridgeUse.Never => Sentences(texts[row.Hint!], texts["settings.noSnowflake"]),
            _ => row.Hint is null ? null : texts[row.Hint],
        };
    }

    /// <summary>Only what differs from "at once", which the foot of the page says for all.</summary>
    private static string? CountsWhen(SettingsRow row, SettingsFacts facts, Texts texts) => (row.Counts, facts.Connection.IsOn) switch
    {
        (Counts.ReconnectsTor, true) => texts["choice.reconnects"],
        (Counts.FromNextTry, true) => texts["settings.nextTry"],
        (Counts.FromNextConnection, true) => texts["settings.nextConnection"],
        _ => null,
    };

    /// <summary>What keeps OnionHop from connecting although the value itself is allowed.</summary>
    private static string? ProblemOf(RowId row, AppSettings settings, SettingsFacts facts, Texts texts) => row switch
    {
        RowId.TorOnly => facts.TorOnlyAsked is null ? ProblemOfTorOnly(facts.TorOnlyRefused, facts.Connection.TorOnly, texts) : null,
        RowId.SocksPort when facts.Connection.TakenPort == settings.Get(SettingsRegistry.SocksPort) => texts["settings.portTaken"],
        RowId.UpstreamAddress when settings.Get(SettingsRegistry.UpstreamAddress) is null => texts["settings.upstreamMissing"],
        RowId.MyCountryDirect when settings.Get(SettingsRegistry.MyCountryDirect) && settings.Get(SettingsRegistry.BridgeCountry) is null => texts["apps.countryMissing"],
        RowId.UpstreamUser when facts.HasLostLogin && settings.Get(SettingsRegistry.UpstreamLogin) is null => texts["settings.passwordLost"],
        RowId.ShareInterface when settings.Get(SettingsRegistry.ShareLan) && facts.Cards is { } cards && settings.Get(SettingsRegistry.ShareInterface) is { } chosen && LanAddressFinder.Named(cards, chosen) is null =>
            texts["settings.shareGone"],
        _ => null,
    };

    /// <summary>A refusal alone does not say what counts now.</summary>
    private static string? ProblemOfTorOnly(ReasonCode? refused, TorOnlyState now, Texts texts) => Sentences(
        refused is { } why ? texts[$"reason.{HomeText.NameOf(why)}"] : null,
        now switch
        {
            TorOnlyState.Damaged => Sentences(texts["home.torOnlyOpen"], texts["settings.torOnlyAgain"]),
            _ when refused is null => null,
            TorOnlyState.On => texts["settings.torOnlyStaysOn"],
            _ => texts["settings.torOnlyStaysOff"],
        });

    private static string? PlaceholderOf(RowId row, AppSettings settings, Texts texts) => row switch
    {
        RowId.Fronts or RowId.OwnEndings => texts["settings.none"],
        RowId.EntryRelay or RowId.ExitRelay => texts["settings.noRelay"],
        RowId.TunnelMtu => texts["settings.auto"],
        RowId.UpstreamAddress => "proxy.example:1080",
        RowId.UpstreamUser => texts["settings.noProxy"],
        RowId.UpstreamPassword => texts[settings.Get(SettingsRegistry.UpstreamLogin)?.Password is null ? "settings.none" : "settings.passwordSaved"],
        _ => null,
    };

    private static bool IsThere(RowId row, AppSettings settings, SettingsFacts facts) => row switch
    {
        RowId.Addresses => settings.Get(SettingsRegistry.ShareLan) && facts.Connection.Ports?.Shared.IsEmpty == false,
        RowId.AllowedPorts => !settings.Get(SettingsRegistry.AllowedPorts).IsEmpty,
        RowId.UpstreamAddress or RowId.UpstreamUser or RowId.UpstreamPassword => settings.Get(SettingsRegistry.UpstreamType) != UpstreamProxyType.None,
        _ => true,
    };

    /// <summary>For a phone or a television (#85). The same addresses for both kinds of proxy.</summary>
    private static ImmutableArray<AddressLine> AddressesOf(LocalPorts? ports, Texts texts) => ports is null ? [] :
    [
        .. from place in ports.Shared
           from line in new (string Kind, int? Port)[] { ("SOCKS5", place.Port), ("HTTP", ports.Http) }
           where line.Port is not null
           select new AddressLine(texts.Language.Isolated($"{place.Address}:{line.Port}"), texts.Say("protect.shareAddress", line.Kind), $"{place.Address}:{line.Port}"),
    ];

    private static string? Sentences(params ReadOnlySpan<string?> parts)
    {
        var all = string.Empty;
        foreach (var part in parts)
        {
            if (string.IsNullOrEmpty(part)) continue;

            // Some hints of the drawing are only a word or two and have no full stop.
            var end = all.Length == 0 || all[^1] is '.' or '。' or '؟' or '?' ? "" : ".";
            all = all.Length == 0 ? part : $"{all}{end} {part}";
        }

        return all.Length == 0 ? null : all;
    }
}
