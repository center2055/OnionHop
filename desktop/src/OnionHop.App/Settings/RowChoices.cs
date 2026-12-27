using System.Collections.Immutable;
using System.Globalization;
using OnionHop.App.Controls;
using OnionHop.App.Home;
using OnionHop.App.Languages;
using OnionHop.App.Relays;
using OnionHop.Core.Connecting;
using OnionHop.Core.Net;
using OnionHop.Core.Relays;
using OnionHop.Core.Settings;

namespace OnionHop.App.Settings;

/// <summary>The lines of the lists. Their values are the words that are saved.</summary>
internal static class RowChoices
{
    private static readonly ImmutableArray<int> Seconds = [30, 60, 90, 120];
    private static readonly ImmutableArray<int> Minutes = [10, 30, 60];

    public static ImmutableArray<Choice> Of(RowId row, AppSettings settings, SettingsFacts facts, Texts texts) => row switch
    {
        RowId.StartWithComputer => [Word(texts, StartWithComputer.Off, "settings.off"), Word(texts, StartWithComputer.Window, "settings.on"), Word(texts, StartWithComputer.Tray, "settings.inTray")],
        RowId.Theme => [Word(texts, Theme.System, "settings.system"), Word(texts, Theme.Dark, "settings.dark"), Word(texts, Theme.Light, "settings.light")],
        RowId.Language => [Automatic(texts, "settings.system"), .. Language.All.Select(language => new Choice(language.Code, language.OwnName))],
        RowId.TextSize => [.. SettingsRegistry.TextSize.Words.Select(size => new Choice(size, texts.Language.Percent(int.Parse(size, CultureInfo.InvariantCulture))))],
        RowId.Coverage => InWords(HomePicks.Modes(texts)),
        RowId.ExitCountry => Exits(settings, facts.Relays, texts),
        RowId.Engine =>
        [
            Word(texts, TorEngineKind.Classic, "settings.classicTor") with { Hint = texts["settings.classicTorHint"] },
            new(WordOf(TorEngineKind.ArtiHop), "ArtiHop", texts["settings.artiHopHint"]),
        ],
        RowId.Bridges =>
        [
            // The last line of the list on Home opens the kinds. Here each has a line of its own.
            .. InWords(HomePicks.Ways(BridgeUse.Automatic, BridgeUse.Obfs4, texts)[..^1]),
            .. BridgeKinds.Uses.Select(use => new Choice(WordOf(use), HomePicks.NameOf(use, texts), BridgeKinds.TipOf(BridgeKinds.KindOf(use), texts))),
        ],
        RowId.TryFirst => [Automatic(texts, "settings.auto"), .. BridgeKinds.Uses.Select(use => BridgeKinds.KindOf(use)!.Value).Select(kind => new Choice(WordOf(kind), BridgeKinds.NameOf(kind, texts), BridgeKinds.TipOf(kind, texts)))],
        RowId.BridgeCountry => [Automatic(texts, "settings.auto"), .. AllCountries(texts)],
        RowId.EntryCountry => [Automatic(texts, "settings.anyCountry"), .. AllCountries(texts)],
        RowId.Timeout => [Automatic(texts, "settings.auto"), .. Numbers(Seconds, settings.Get(SettingsRegistry.Timeout), "settings.seconds", texts), new("0", texts["settings.noLimit"])],
        RowId.CircuitMinutes => Numbers(Minutes, settings.Get(SettingsRegistry.CircuitMinutes), "settings.minutes", texts),
        RowId.TorIpv6 or RowId.TorPadding => [Automatic(texts, "settings.auto"), new(RowValues.On, texts["settings.on"]), new(RowValues.Off, texts["settings.off"])],
        RowId.TunnelStack => [new("gvisor", "gVisor"), new("system", texts["settings.system"]), new("mixed", texts["settings.stackMixed"])],
        RowId.ShareInterface => Addresses(settings, facts, texts),
        RowId.UpstreamType => [Word(texts, UpstreamProxyType.None, "settings.noProxy"), new(WordOf(UpstreamProxyType.Socks5), "SOCKS5"), new(WordOf(UpstreamProxyType.Https), "HTTPS")],
        _ => [],
    };

    private static ImmutableArray<Choice> Exits(AppSettings settings, RelayList relays, Texts texts)
    {
        var countries = HomePicks.Exits(RelayPicks.CountsOf(relays, RelayEnd.Exit), "", texts).Select(country => country.Value is "" ? country with { Value = RowValues.Auto } : country).ToList();

        // Its last exit can have left the network. Without a line the list would show nothing.
        if (settings.Get(SettingsRegistry.ExitCountry) is { } chosen && !countries.Exists(country => Equals(country.Value, chosen))) countries.Add(new Choice(chosen, texts.Language.CountryName(chosen)));

        // It was chosen by its fingerprint and has no line of its own otherwise.
        return settings.Get(SettingsRegistry.ExitRelay) is { } relay ? [new Choice(RowValues.OneRelay, texts.Say("exit.oneRelay", HomeText.ShortFingerprint(relay))), .. countries] : [.. countries];
    }

    private static IEnumerable<Choice> AllCountries(Texts texts) =>
        Countries.All.Select(code => new Choice(code, texts.Language.CountryName(code))).OrderBy(country => country.Text, texts.Language.Order);

    /// <summary>A number from the command line or from 3.x has a line too, or the list would show nothing.</summary>
    private static ImmutableArray<Choice> Numbers(ImmutableArray<int> usual, int? chosen, string key, Texts texts) =>
        [.. usual.Concat(chosen is > 0 and { } own ? [own] : []).Distinct().Order().Select(number => new Choice(number.ToString(CultureInfo.InvariantCulture), texts.Say(key, number)))];

    /// <summary>
    /// The name of an adapter stays the same when the router hands out another address, so that is what is saved. Only a second
    /// address of the same adapter has to be named itself.
    /// </summary>
    private static ImmutableArray<Choice> Addresses(AppSettings settings, SettingsFacts facts, Texts texts)
    {
        var found = LanAddressFinder.Find(facts.Cards ?? []);
        var choices = found.Select((address, i) => new Choice(found.Take(i).Any(other => other.Card == address.Card) ? $"{address.Address}" : address.Card, $"{address.Address}", address.Card)).ToList();
        var chosen = settings.TextOf(SettingsRegistry.ShareInterface);
        if (chosen != RowValues.Auto && !choices.Any(choice => Equals(choice.Value, chosen))) choices.Add(new Choice(chosen, chosen));
        return [new Choice(RowValues.Auto, texts["settings.all"]), .. choices];
    }

    private static ImmutableArray<Choice> InWords(ImmutableArray<Choice> choices) => [.. choices.Select(choice => choice with { Value = WordOf((Enum)choice.Value!) })];

    private static Choice Word(Texts texts, Enum value, string key) => new(WordOf(value), texts[key]);

    private static Choice Automatic(Texts texts, string key) => new(RowValues.Auto, texts[key]);

    /// <summary>As the settings write it.</summary>
    private static string WordOf(Enum value) => $"{value}".ToLowerInvariant();
}
