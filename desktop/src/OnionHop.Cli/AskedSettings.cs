using System.Collections.Immutable;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;

namespace OnionHop.Cli;

/// <summary>What one connect uses.</summary>
/// <param name="Settings">The saved settings with the options over them. This is never saved.</param>
/// <param name="Notes">What of the options or the settings does not count, one line each.</param>
/// <param name="Problem">Two options that contradict each other, or null.</param>
internal sealed record Asked(AppSettings Settings, ImmutableArray<string> Notes, string? Problem = null);

/// <summary>
/// Lays the options of connect over the saved settings, with the meaning they have in 3.13. Everything behind it is the
/// same as in the app (#89).
/// </summary>
internal static class AskedSettings
{
    /// <param name="saved">As the user has set it.</param>
    /// <param name="given">The options that were typed.</param>
    /// <param name="system">On which system.</param>
    public static Asked Over(AppSettings saved, IReadOnlyDictionary<string, string> given, SystemKind system)
    {
        if (given.GetValueOrDefault("lan") == Option.Off && given.ContainsKey("lan-interface"))
        {
            return new Asked(saved, [], "--lan off and --lan-interface contradict each other.");
        }

        var notes = ImmutableArray.CreateBuilder<string>();
        var settings = WithCoverage(saved, given, system, notes);
        settings = WithBridges(settings, given, notes);
        settings = WithRoute(settings, given, notes);

        if (given.TryGetValue("lan", out var shares)) settings = settings.With(SettingsRegistry.ShareLan, shares == Option.On);
        if (given.TryGetValue("lan-interface", out var card))
        {
            if (settings.WithText(SettingsRegistry.ShareInterface, card) is not { } shared) return new Asked(saved, [], $"--lan-interface cannot be '{card}'.");
            settings = shared.With(SettingsRegistry.ShareLan, true);
        }

        settings = given.GetValueOrDefault("engine") switch
        {
            null => settings,
            "artihop" => settings.With(SettingsRegistry.Engine, TorEngineKind.ArtiHop),
            _ => settings.With(SettingsRegistry.Engine, TorEngineKind.Classic),
        };
        settings = given.GetValueOrDefault("tun-stack") switch
        {
            null => settings,
            "auto" => settings.WithDefault(SettingsRegistry.TunnelStack),
            var stack => settings.WithText(SettingsRegistry.TunnelStack, stack)!,
        };
        if (given.ContainsKey("tun-stack") && settings.Get(SettingsRegistry.Coverage) == CoverageMode.Browser) notes.Add("--tun-stack counts only with --mode tun.");
        return new Asked(settings, notes.ToImmutable());
    }

    private static AppSettings WithCoverage(AppSettings settings, IReadOnlyDictionary<string, string> given, SystemKind system, ImmutableArray<string>.Builder notes)
    {
        var scope = given.GetValueOrDefault("proxy-scope");
        if (given.GetValueOrDefault("mode") == "tun")
        {
            if (scope is not null) notes.Add("--proxy-scope does not count with --mode tun: the tunnel carries all programs.");

            settings = settings.With(SettingsRegistry.Coverage, CoverageMode.Computer);
            if (given.TryGetValue("block", out var blocks)) return settings.With(SettingsRegistry.Block, blocks == Option.On);

            // The setting is on for everybody from the start, and the block for Windows comes with step 19.
            if (system != SystemKind.Windows || !settings.Get(SettingsRegistry.Block)) return settings;
            notes.Add("Nothing is blocked here while Tor or the tunnel is away. Programs can get out past Tor then.");
            return settings.With(SettingsRegistry.Block, false);
        }

        if (given.GetValueOrDefault("block") == Option.On) notes.Add("--block counts only with --mode tun.");

        // Scripts rely on the proxy where nothing is said, and a tunnel needs rights that a script does not have.
        if (!given.ContainsKey("mode") && settings.Get(SettingsRegistry.Coverage) != CoverageMode.Browser)
        {
            notes.Add("Your settings send more through Tor than this does. Here only programs that use the proxy go through Tor, unless you add --mode tun.");
        }

        // 3.13 sets only the SOCKS proxy of the system if nobody has ever chosen anything. A default does not stand in the
        // file, but whoever has answered the first questions or brought settings from 3.x has looked at it.
        var hasChosen = settings.HasAnswered || settings.IsChanged(SettingsRegistry.ProxyScope);
        settings = settings.With(SettingsRegistry.Coverage, CoverageMode.Browser);
        return scope is not null ? settings.WithText(SettingsRegistry.ProxyScope, scope)!
            : hasChosen ? settings
            : settings.With(SettingsRegistry.ProxyScope, ProxyScope.Socks);
    }

    private static AppSettings WithBridges(AppSettings settings, IReadOnlyDictionary<string, string> given, ImmutableArray<string>.Builder notes)
    {
        if (given.TryGetValue("snowflake-amp", out var amp)) settings = settings.With(SettingsRegistry.AmpCache, amp == Option.On);
        if (given.TryGetValue("sni", out var fronts))
        {
            settings = settings.With(SettingsRegistry.Fronts, OwnFront.Read(fronts));
            var others = fronts.Split([' ', ',', ';', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Where(word => OwnFront.Read(word).IsEmpty).ToList();
            if (others.Count > 0) notes.Add($"--sni: left out, because it is no name of a host: {string.Join(", ", others)}");
        }

        var use = settings.Get(SettingsRegistry.Bridges);
        var type = given.GetValueOrDefault("bridge-type");
        var source = given.GetValueOrDefault("bridge-source");
        var kind = KindOf(type);
        bool? always = given.TryGetValue("bridges", out var text) ? text == Option.On : null;

        // Only another source lifts this choice: whoever wants only their own bridges must never get others (#70).
        if (type == "custom" || source == "custom" || use == BridgeUse.Own && source is null && always != false)
        {
            if (always == false) notes.Add("--bridges off does not count, because your own bridges are chosen.");
            if (kind is not null) notes.Add($"--bridge-type {type} does not count: only your own bridges are used. For others add --bridge-source auto.");
            return settings.With(SettingsRegistry.Bridges, BridgeUse.Own);
        }

        // Whoever has chosen bridges, now or in the settings, never gets a direct try. In some countries it is dangerous.
        var neverDirect = always ?? use is not (BridgeUse.Automatic or BridgeUse.Never);
        var isSmart = given.TryGetValue("smart", out var smart) ? smart == Option.On : use is BridgeUse.Automatic or BridgeUse.Own;
        var only = kind ?? (type is null ? settings.Get(SettingsRegistry.TryFirst) : null);
        if (type is not null) settings = settings.WithDefault(SettingsRegistry.TryFirst);
        if (kind is not null)
        {
            if (always == false) notes.Add($"--bridges off does not count, because --bridge-type {type} is chosen.");
            if (isSmart && !neverDirect) return settings.With(SettingsRegistry.Bridges, BridgeUse.Automatic).With(SettingsRegistry.TryFirst, kind);

            // No other way follows here, because the last one would be the direct one.
            if (smart == Option.On) notes.Add($"--smart on does not count: only {type} is used, so that no direct try can follow. For all kinds of bridges use --bridge-type automatic.");
            return settings.With(SettingsRegistry.Bridges, Only(kind.Value));
        }

        var isOneKind = type is null && use is BridgeUse.Obfs4 or BridgeUse.WebTunnel or BridgeUse.Snowflake or BridgeUse.Meek or BridgeUse.Plain;
        if (isOneKind && always != false && smart == Option.On) notes.Add("--smart on does not count: your settings allow only one kind of bridge. For all kinds use --bridge-type automatic.");
        return settings.With(SettingsRegistry.Bridges, (always, isSmart) switch
        {
            (true, false) when use == BridgeUse.Automatic && only is { } first => Only(first),
            (true, _) => isOneKind ? use : BridgeUse.Always,
            (false, true) => BridgeUse.Automatic,
            (false, false) => BridgeUse.Never,

            // "automatic", or a kind that is gone.
            (null, false) when type is not null => BridgeUse.Always,
            (null, true) when type is not null => neverDirect ? BridgeUse.Always : BridgeUse.Automatic,

            // Only --smart or --bridge-source. The choice in the settings stays as far as it fits.
            (null, false) when use == BridgeUse.Automatic => only is { } first ? Only(first) : BridgeUse.Never,
            (null, true) when use == BridgeUse.Never => BridgeUse.Automatic,
            _ when use == BridgeUse.Own => BridgeUse.Always, // Another source was asked for.
            _ => use,
        });
    }

    private static AppSettings WithRoute(AppSettings settings, IReadOnlyDictionary<string, string> given, ImmutableArray<string>.Builder notes)
    {
        // A single relay counts more than a country. What is typed now counts more than what is saved, so the other one goes.
        if (given.TryGetValue("exit", out var exit)) settings = settings.WithDefault(SettingsRegistry.ExitRelay).WithText(SettingsRegistry.ExitCountry, exit)!;
        if (given.TryGetValue("entry", out var entry)) settings = settings.WithDefault(SettingsRegistry.EntryRelay).WithText(SettingsRegistry.EntryCountry, entry)!;
        if (given.TryGetValue("exit-fingerprint", out var relay))
        {
            if (exit is null) settings = settings.WithDefault(SettingsRegistry.ExitCountry);
            settings = settings.WithText(SettingsRegistry.ExitRelay, relay)!;
        }

        if (!given.TryGetValue("strict-exit-fingerprint", out var isStrict)) return settings;
        if (isStrict == Option.Off && settings.Get(SettingsRegistry.ExitRelay) is null) notes.Add("--strict-exit-fingerprint counts only with a relay (--exit-fingerprint).");
        return settings.With(SettingsRegistry.ExitMayChange, isStrict == Option.Off);
    }

    /// <summary>Null for all words that name no single kind.</summary>
    private static Transport? KindOf(string? type) => type switch
    {
        "obfs4" => Transport.Obfs4,
        "webtunnel" => Transport.WebTunnel,
        "snowflake" => Transport.Snowflake,
        "meek" => Transport.Meek,
        "plain" => Transport.Plain,
        _ => null,
    };

    private static BridgeUse Only(Transport kind) => kind switch
    {
        Transport.Obfs4 => BridgeUse.Obfs4,
        Transport.WebTunnel => BridgeUse.WebTunnel,
        Transport.Snowflake => BridgeUse.Snowflake,
        Transport.Meek => BridgeUse.Meek,
        _ => BridgeUse.Plain,
    };
}
