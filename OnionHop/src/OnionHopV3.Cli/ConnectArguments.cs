namespace OnionHopV3.Cli;

/// <summary>
/// Reads the options of `connect` and `plan`. A mistake is reported instead of ignored: "--mode vpn" or "-mode tun"
/// used to connect in Proxy Mode while the user believed the whole computer went through Tor.
/// </summary>
internal static class ConnectArguments
{
    internal static readonly HashSet<string> KnownOptions = new(StringComparer.OrdinalIgnoreCase)
    {
        "mode", "smart", "hold", "bridges", "bridge-type", "censored", "tun-core", "tun-stack", "proxy-scope",
        "dns", "onion-dns-proxy", "snowflake-amp", "engine", "bridge-source", "lan", "lan-interface", "sni",
        "exit", "exit-country", "location", "country", "entry", "entry-country",
        "exit-fingerprint", "fingerprint", "strict-exit-fingerprint"
    };

    // The options that decide what is protected and how: what to suggest, and every value they accept.
    private static readonly Dictionary<string, (string Hint, string[] Values)> CheckedValues = new(StringComparer.OrdinalIgnoreCase)
    {
        ["mode"] = ("proxy or tun", ["proxy", "tun"]),
        ["proxy-scope"] = ("system, socks or local", ["system", "socks", "local"]),
        ["bridges"] = ("on or off", ["on", "off", "true", "false", "yes", "no", "y", "n", "1", "0"]),
        ["bridge-type"] = ("automatic, obfs4, snowflake, webtunnel, conjure, dnstt, meek-azure, vanilla or custom",
            ["automatic", "auto", "obfs4", "snowflake", "webtunnel", "conjure", "dnstt", "meek-azure", "meek", "vanilla", "custom"]),
        ["bridge-source"] = ("auto, online, collector, offline or custom",
            ["auto", "online", "moat", "service", "collector", "offline", "custom", "custom list"]),
        ["tun-stack"] = ("gvisor, mixed or system", ["gvisor", "mixed", "system", "auto"]),
        ["engine"] = ("auto, classic, arti or artihop", ["auto", "automatic", "classic", "tor", "arti", "artihop", "fast", "2-hop"])
    };

    /// <summary>The options by name, and in <paramref name="problem"/> the first mistake, or null.</summary>
    public static Dictionary<string, string> Parse(IReadOnlyList<string> args, out string? problem)
    {
        problem = null;
        var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < args.Count; i++)
        {
            var token = args[i];
            if (!token.StartsWith("--", StringComparison.Ordinal))
            {
                problem ??= $"'{token}' does not belong to any option. Options start with two dashes, for example --mode tun.";
                continue;
            }

            var eq = token.IndexOf('=');
            var key = eq >= 0 ? token[2..eq] : token[2..];
            var hasValue = eq >= 0 || (i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal));
            options[key] = eq >= 0 ? token[(eq + 1)..] : hasValue ? args[++i] : "true";
            problem ??= FindProblem(key, options[key], hasValue);
        }

        return options;
    }

    private static string? FindProblem(string key, string value, bool hasValue)
    {
        if (!KnownOptions.Contains(key))
        {
            return $"Unknown option --{key}. Type `help` for the list.";
        }

        // An empty value counts as not given, so "--mode=$MODE" works in a script that leaves it empty.
        if (!CheckedValues.TryGetValue(key, out var known) || string.IsNullOrWhiteSpace(value) ||
            known.Values.Contains(value.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            return null;
        }

        return hasValue ? $"--{key} cannot be '{value}'. Use {known.Hint}." : $"--{key} needs a value: {known.Hint}.";
    }
}
