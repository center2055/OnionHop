using System.Collections.Immutable;
using System.Globalization;
using OnionHop.Core.Settings;

namespace OnionHop.App.Settings;

/// <summary>What became of something that a row was told.</summary>
/// <param name="Settings">With the new value. Null: it is not allowed.</param>
/// <param name="Problem">Why not.</param>
internal sealed record RowAnswer(AppSettings? Settings, Refusal? Problem)
{
    public static implicit operator RowAnswer(AppSettings settings) => new(settings, null);

    public static implicit operator RowAnswer(Refusal problem) => new(null, problem);
}

/// <param name="Key">The key of the sentence.</param>
/// <param name="Values">What stands in it.</param>
internal sealed record Refusal(string Key, params ImmutableArray<object> Values);

/// <summary>
/// Between what a row shows and what is saved. A switch says "on" or "off", a list the word of the setting, and a field what
/// people type: entries with commas between them, or nothing if OnionHop decides.
/// </summary>
internal static class RowValues
{
    public const string On = "on";
    public const string Off = "off";
    public const string Auto = "auto";

    /// <summary>Stands in the list of countries while a single relay is chosen.</summary>
    public const string OneRelay = "relay";

    /// <summary>What most firewalls let out.</summary>
    private static readonly ImmutableArray<int> UsualPorts = [80, 443];

    public static string Read(SettingsRow row, AppSettings settings, UpdateChannel usual) => row.Id switch
    {
        RowId.Previews => OnOff((settings.Get(SettingsRegistry.UpdateChannel) ?? usual) == UpdateChannel.Preview),
        RowId.SystemProxy => OnOff(settings.Get(SettingsRegistry.ProxyScope) != ProxyScope.Local),
        RowId.OnlySocks => OnOff(settings.Get(SettingsRegistry.ProxyScope) == ProxyScope.Socks),
        RowId.ExitCountry when settings.Get(SettingsRegistry.ExitRelay) is not null => OneRelay,
        RowId.OnlySomePorts => OnOff(!settings.Get(SettingsRegistry.AllowedPorts).IsEmpty),
        RowId.Fronts => string.Join(", ", settings.Get(SettingsRegistry.Fronts).Where(front => front.IsOn).Select(front => front.Name)),
        RowId.UpstreamUser => settings.Get(SettingsRegistry.UpstreamLogin)?.User ?? "",

        // Not even as dots: how many there are would already say something.
        RowId.UpstreamPassword => "",
        _ when row is { Kind: RowKind.Field, Setting: { } setting } => settings.TextOf(setting) is var text && text == Auto ? "" : text.ReplaceLineEndings(", "),
        _ => row.Setting is null ? "" : settings.TextOf(row.Setting),
    };

    /// <param name="row">What was changed.</param>
    /// <param name="typed">What it says now.</param>
    /// <param name="settings">What counts until now.</param>
    public static RowAnswer Write(SettingsRow row, string typed, AppSettings settings) => row.Id switch
    {
        RowId.Previews => settings.With(SettingsRegistry.UpdateChannel, typed == On ? UpdateChannel.Preview : UpdateChannel.Stable),
        RowId.SystemProxy => settings.With(SettingsRegistry.ProxyScope, typed == On ? ProxyScope.System : ProxyScope.Local),
        RowId.OnlySocks => settings.With(SettingsRegistry.ProxyScope, typed == On ? ProxyScope.Socks : ProxyScope.System),
        RowId.ExitCountry => typed == OneRelay ? settings : Text(settings.WithDefault(SettingsRegistry.ExitRelay), SettingsRegistry.ExitCountry, typed),
        RowId.OnlySomePorts => settings.With(SettingsRegistry.AllowedPorts, typed == On ? UsualPorts : []),
        RowId.Fronts => Fronts(settings, typed),
        RowId.UpstreamAddress => Address(settings, typed.Trim()),
        RowId.UpstreamUser => User(settings, typed.Trim()),
        RowId.UpstreamPassword => Password(settings, typed),
        _ when typed.Trim().Length == 0 => settings.WithDefault(row.Setting!),
        RowId.SocksPort or RowId.HttpPort => Port(settings, row.Setting!, typed),
        _ when row is { Kind: RowKind.Field, Setting.IsList: true } => Entries(settings, row.Setting, typed),
        _ => Text(settings, row.Setting!, row.Kind == RowKind.Field ? InLatinDigits(typed) : typed),
    };

    /// <summary>Whether somebody has chosen something else than a new OnionHop has.</summary>
    public static bool IsChanged(SettingsRow row, AppSettings settings) => row.Id switch
    {
        // The two switches share one setting, and each stands only for its part of it.
        RowId.SystemProxy => settings.Get(SettingsRegistry.ProxyScope) == ProxyScope.Local,
        RowId.OnlySocks => settings.Get(SettingsRegistry.ProxyScope) == ProxyScope.Socks,

        // One sign for the switch and none for what belongs to it: both go back together.
        RowId.AllowedPorts or RowId.UpstreamPassword => false,
        _ => row is { Setting: { } setting, Kind: not RowKind.Link } && settings.IsChanged(setting),
    };

    private static RowAnswer Text(AppSettings settings, Setting setting, string typed)
    {
        if (settings.WithText(setting, typed) is { } changed) return changed;
        if (setting.Range is var (from, to)) return new Refusal("settings.badNumber", $"{from}", $"{to}");
        return setting == SettingsRegistry.EntryRelay || setting == SettingsRegistry.ExitRelay ? new Refusal("settings.badRelay") : new Refusal("settings.badEntries", typed.Trim());
    }

    /// <summary>Both would want the same place, and the second one would not get it.</summary>
    private static RowAnswer Port(AppSettings settings, Setting setting, string typed)
    {
        var answer = Text(settings, setting, InLatinDigits(typed));
        return answer.Settings is { } changed && changed.Get(SettingsRegistry.SocksPort) == changed.Get(SettingsRegistry.HttpPort) ? new Refusal("settings.samePort") : answer;
    }

    private static RowAnswer Entries(AppSettings settings, Setting setting, string typed)
    {
        var entries = Split(InLatinDigits(typed));
        var wrong = entries.Where(entry => settings.WithText(setting, entry) is null).ToList();
        return wrong.Count > 0 ? new Refusal("settings.badEntries", string.Join(", ", wrong)) : settings.WithText(setting, string.Join('\n', entries.Distinct(StringComparer.OrdinalIgnoreCase)))!;
    }

    /// <summary>Some were switched off in OnionHop 3. They stay off until somebody types them again.</summary>
    private static RowAnswer Fronts(AppSettings settings, string typed)
    {
        // Out of a whole web address only the name counts.
        var entries = Split(typed).Select(entry => (Entry: entry, Names: OwnFront.Read(entry))).ToList();
        var wrong = entries.Where(entry => entry.Names.IsEmpty).Select(entry => entry.Entry).ToList();
        if (wrong.Count > 0) return new Refusal("settings.badEntries", string.Join(", ", wrong));

        var on = entries.SelectMany(entry => entry.Names).DistinctBy(front => front.Name.ToUpperInvariant()).ToImmutableArray();
        var off = settings.Get(SettingsRegistry.Fronts).Where(front => !front.IsOn && !on.Any(other => other.Name.Equals(front.Name, StringComparison.OrdinalIgnoreCase)));
        return settings.With(SettingsRegistry.Fronts, [.. on, .. off]);
    }

    private static RowAnswer Address(AppSettings settings, string typed)
    {
        // Copied from a browser or from a manual.
        var address = typed.Split("://", 2)[^1].TrimEnd('/');
        return settings.WithText(SettingsRegistry.UpstreamAddress, address.Length == 0 ? Auto : InLatinDigits(address)) is { } changed ? changed : new Refusal("settings.badAddress", "proxy.example:1080");
    }

    /// <summary>Without a name there is no login, so the password goes with it.</summary>
    private static RowAnswer User(AppSettings settings, string typed)
    {
        if (typed.Length == 0) return settings.WithDefault(SettingsRegistry.UpstreamLogin);
        return typed.Contains(':', StringComparison.Ordinal) ? new Refusal("settings.badUser") : Login(settings, new ProxyLogin(typed, settings.Get(SettingsRegistry.UpstreamLogin)?.Password));
    }

    private static RowAnswer Password(AppSettings settings, string typed)
    {
        // The field never shows the saved one, so an empty one says nothing about it.
        if (typed.Length == 0) return settings;
        return settings.Get(SettingsRegistry.UpstreamLogin) is { } login ? Login(settings, login with { Password = typed }) : new Refusal("settings.passwordAlone");
    }

    private static RowAnswer Login(AppSettings settings, ProxyLogin login)
    {
        var text = login.Password is null ? login.User : $"{login.User}:{login.Password}";

        // The form has a word that means none, and signs that it does not allow. Neither may look as if it had been saved.
        return settings.WithText(SettingsRegistry.UpstreamLogin, text) is { } changed && changed.Get(SettingsRegistry.UpstreamLogin) == login
            ? changed
            : new Refusal("settings.badEntries", login.Password is null ? login.User : "***");
    }

    /// <summary>People write lists with every kind of sign between the entries, also with those of their own script.</summary>
    private static ImmutableArray<string> Split(string typed) =>
        [.. typed.Split([',', ';', '،', '؛', '，', '；', '\n', '\r', '\t', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

    /// <summary>A Persian keyboard writes its own digits, and only the Latin ones are a number for everybody else.</summary>
    private static string InLatinDigits(string typed) =>
        string.Concat(typed.Select(sign => char.IsDigit(sign) ? (char)('0' + CharUnicodeInfo.GetDecimalDigitValue(sign)) : sign));

    private static string OnOff(bool isOn) => isOn ? On : Off;
}
