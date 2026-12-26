using System.Collections.Immutable;
using OnionHop.Core.Settings;

namespace OnionHop.Cli;

/// <summary>What somebody has typed behind a command.</summary>
/// <param name="Given">By the name of the option, in the words of <see cref="Option.Read"/>.</param>
/// <param name="Warnings">One line for each thing that V4 does in another way than asked for.</param>
/// <param name="Problem">The first mistake, or null. With one, nothing else counts.</param>
internal sealed record OptionsRead(ImmutableDictionary<string, string> Given, ImmutableArray<string> Warnings, string? Problem);

/// <summary>
/// The options of connect: all of 3.x with all their values, because services and scripts use them. A mistake ends the
/// command: "--mode vpn" and "-mode tun" once connected without the tunnel, and the user did not know (3.13).
/// </summary>
internal static class ConnectOptions
{
    private const string Countries = "auto or the two letters of a country, for example de";

    /// <summary>In the order of the help.</summary>
    public static ImmutableArray<Option> All { get; } =
    [
        Option.Choice("mode", "proxy or tun", ["proxy", "tun"], "proxy: programs that use the system's proxy. tun: the whole computer"),
        Option.Choice("proxy-scope", "system, socks or local", ["system", "socks", "local"], "system: programs that ask the system use Tor. socks: only for SOCKS. local: the system is left alone"),
        Option.Switch("smart", "off: only the way you have chosen, no other one is tried"),
        Option.Switch("bridges", "on: always a bridge, never a direct try"),
        Option.Choice(
            "bridge-type", "automatic, obfs4, webtunnel, snowflake, meek, vanilla or custom",
            ["automatic|auto", "obfs4", "snowflake", "webtunnel", "conjure", "dnstt", "meek|meek-azure", "plain|vanilla", "custom"],
            "this kind first, with --smart off only this kind. custom: your own bridges") with
        {
            Warning = kind => kind is "conjure" or "dnstt" ? $"--bridge-type {kind} is not in this version. OnionHop chooses the kind of bridge itself." : null,
        },
        Option.Choice(
            "bridge-source", "auto or custom", ["auto", "online|moat|service", "collector", "offline", "custom|custom list"],
            "custom: only your own bridges") with
        {
            Warning = source => source is "auto" or "custom" ? null : $"--bridge-source {source} is not needed any more: OnionHop uses all its lists together.",
        },
        new Option("sni", "names of hosts, for example a.example,b.example", ReadFronts, "your own fronts for snowflake and meek bridges"),
        Option.Switch("snowflake-amp", "reach Snowflake through the AMP cache"),
        Option.Of(SettingsRegistry.ExitCountry, "exit", Countries, "the country that websites see") with { OtherNames = ["exit-country", "location", "country"] },
        Option.Of(SettingsRegistry.EntryCountry, "entry", Countries, "the country of the first relay, only without a bridge") with { OtherNames = ["entry-country"] },
        Option.Of(SettingsRegistry.ExitRelay, "exit-fingerprint", "none or the 40 letters and digits of a relay", "always this exit relay") with { OtherNames = ["fingerprint"] },
        Option.Switch("strict-exit-fingerprint", "off: take another exit while that relay is gone"),
        Option.Choice("engine", "auto, classic or artihop", ["auto|automatic", "classic|tor", "arti", "artihop|fast|2-hop"], "artihop: two relays instead of three. It is faster and protects less") with
        {
            Warning = engine => engine == "arti" ? "--engine arti is not in this version. The classic Tor is used." : null,
        },
        Option.Switch("lan", "let other devices in your network use Tor"),
        // "auto" would mean all of them. On a router that is the side towards the internet too.
        new Option(
            "lan-interface", "the name or the address of a network adapter", text => text.Equals("auto", StringComparison.OrdinalIgnoreCase) ? null : text,
            "the same, but only on this adapter, for example wlan0"),
        Option.Choice("tun-stack", "gvisor, mixed or system", ["gvisor", "mixed", "system", "auto"], "who handles the packets of the tunnel"),
        Option.Switch("hold", "keep running until you end it. Off: only try whether it connects"),
        Option.Switch("json", "one JSON object for each change, for scripts"),
        Option.Choice("tun-core", "sing-box", ["sing-box|singbox", "xray"], "") with
        {
            Warning = core => core == "xray" ? "--tun-core xray is not in this version. The tunnel uses sing-box." : null,
        },
        Option.Gone("dns", "in the tunnel all names are looked up through Tor."),
        Option.Gone("censored", "OnionHop finds out itself what works in your network."),
        Option.Gone("onion-dns-proxy", "programs reach .onion addresses through the ports or the tunnel, and the DNS of the system stays as it is."),
    ];

    /// <param name="words">What stands behind the command.</param>
    /// <param name="known">The options that this command has.</param>
    public static OptionsRead Read(IReadOnlyList<string> words, ImmutableArray<Option> known)
    {
        var given = ImmutableDictionary.CreateBuilder<string, string>();
        var warnings = ImmutableSortedDictionary.CreateBuilder<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < words.Count; i++)
        {
            var word = words[i];
            if (!word.StartsWith("--", StringComparison.Ordinal))
            {
                return Mistake($"'{word}' does not belong to any option. Options start with two dashes, for example --mode tun.");
            }

            var equals = word.IndexOf('=', StringComparison.Ordinal);
            var name = equals < 0 ? word[2..] : word[2..equals];
            var next = equals < 0 && i + 1 < words.Count && !words[i + 1].StartsWith("--", StringComparison.Ordinal) ? words[++i] : null;
            var text = equals < 0 ? next : word[(equals + 1)..];

            var option = known.FirstOrDefault(option => option.OtherNames.Prepend(option.Name).Contains(name.Trim(), StringComparer.OrdinalIgnoreCase));
            if (option is null) return Mistake($"Unknown option --{name}. Type `help` for the list.");
            if (text is null && !option.IsSwitch) return Mistake($"--{name} needs a value: {option.Values}.");

            // A script writes "--mode=$MODE" and leaves it empty. That is the same as without the option.
            if (text is not null && string.IsNullOrWhiteSpace(text)) continue;
            if (option.Read(text?.Trim() ?? Option.On) is not { } value) return Mistake($"--{name} cannot be '{text}'. Use {option.Values}.");

            // The last one counts, also for what is said about it.
            given[option.Name] = value;
            warnings.Remove(option.Name);
            if (option.Warning(value) is { } warning) warnings.Add(option.Name, warning);
        }

        return new OptionsRead(given.ToImmutable(), [.. warnings.Values], null);

        static OptionsRead Mistake(string problem) => new(ImmutableDictionary<string, string>.Empty, [], problem);
    }

    /// <summary>One in each line, as the setting has them.</summary>
    private static string? ReadFronts(string text) => OwnFront.Read(text) is { IsEmpty: false } fronts ? string.Join('\n', fronts.Select(front => front.Name)) : null;
}
