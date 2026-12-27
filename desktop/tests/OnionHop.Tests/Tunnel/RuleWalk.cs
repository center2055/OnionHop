using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OnionHop.Tests.Tunnel;

/// <summary>What exists outside: the addresses of sites and what the site lists hold.</summary>
internal sealed record Outside(IReadOnlyDictionary<string, string> Sites, IReadOnlyDictionary<string, string[]> Lists);

/// <summary>
/// Goes through the rules of a configuration as sing-box does and says where a question or a connection ends. It reads the
/// text and not our types, and a field that it does not know is an error. GitHub runs the same rules with the real program.
/// </summary>
internal sealed class RuleWalk(string config, Outside outside)
{
    private readonly JsonElement _config = JsonDocument.Parse(config).RootElement;

    /// <summary>Whether the helper has said that Tor can answer.</summary>
    public bool TorReady { get; init; } = true;

    /// <summary>False: the server behind Tor is too slow, its certificate is not the right one, or there is no Tor.</summary>
    public bool HasAnswerBehindTor { get; init; } = true;

    /// <summary>False: the server of the network does not answer.</summary>
    public bool HasAnswerInNetwork { get; init; } = true;

    /// <summary>The answer to a question: who gave it, or what it was.</summary>
    public string Ask(string? program, string name, string type = "A")
    {
        var question = new Facts(program) { Question = type, Name = name };
        foreach (var rule in _config.GetProperty("dns").GetProperty("rules").EnumerateArray())
        {
            if (!Fits(rule, question)) continue;
            switch (rule.GetProperty("action").GetString())
            {
                case "evaluate":
                    var server = rule.GetProperty("server").GetString()!;
                    question = question with { Asked = null, Address = null, Rcode = null };
                    if (!(server == "through-tor" ? HasAnswerBehindTor : HasAnswerInNetwork)) break;
                    question = question with { Asked = server, Address = outside.Sites.GetValueOrDefault(name), Rcode = outside.Sites.ContainsKey(name) ? "NOERROR" : "NXDOMAIN" };
                    break;
                case "respond": return question.Asked!;
                case "route": return rule.GetProperty("server").GetString()!;
                case "reject": return "refused";
                case "predefined": return rule.GetProperty("rcode").GetString() switch { "NOERROR" => "empty", "NXDOMAIN" => "not there", _ => "failed" };
                case var action: throw new InvalidOperationException($"No action for names: {action}");
            }
        }

        return _config.GetProperty("dns").GetProperty("final").GetString()!;
    }

    /// <summary>
    /// The whole way of a program: a name is asked first, and the connection goes to the answer. On Windows the system asks
    /// for all programs. <paramref name="saysName"/> is the name in the first packet.
    /// </summary>
    public string Connect(string? program, string target, string protocol, int port, int? user = null, string? saysName = null, string? asker = null)
    {
        var connection = new Facts(program) { Protocol = protocol, Port = port, User = user };
        if (IPAddress.TryParse(target, out _)) return Way(connection with { Address = target }, saysName);

        return Ask(asker ?? program, target) switch
        {
            // The tunnel turns a made-up address back into the name.
            "fake" => Way(connection with { Name = target }, saysName),
            "network" or "through-tor" => Way(connection with { Address = outside.Sites[target] }, saysName),
            "refused" => "refused",
            _ => "no address",
        };
    }

    /// <summary>A browser on Windows goes to the port for .onion names and says there where it wants to go.</summary>
    public string ConnectThroughPort(string program, string target, int port) =>
        Way(new Facts(program) { Inbound = "onion-in", Name = target, Protocol = "tcp", Port = port }, saysName: null);

    private string Way(Facts connection, string? saysName)
    {
        foreach (var rule in _config.GetProperty("route").GetProperty("rules").EnumerateArray())
        {
            if (!Fits(rule, connection)) continue;
            switch (rule.GetProperty("action").GetString())
            {
                case "sniff": connection = connection with { Name = saysName ?? connection.Name }; break;
                case "route": return Out(rule.GetProperty("outbound").GetString()!);
                case "reject": return "refused";
                case "hijack-dns": return "tunnel answers";
                case var action: throw new InvalidOperationException($"No action for connections: {action}");
            }
        }

        return Out(_config.GetProperty("route").GetProperty("final").GetString()!);
    }

    private string Out(string tag)
    {
        var way = _config.GetProperty("outbounds").EnumerateArray().Single(o => o.GetProperty("tag").GetString() == tag);
        return way.GetProperty("type").GetString() == "direct" ? "direct"
            : way.TryGetProperty("password", out var login) ? $"Tor, login {login.GetString()}" : "Tor";
    }

    private bool Fits(JsonElement rule, Facts facts)
    {
        var turned = rule.TryGetProperty("invert", out var invert) && invert.GetBoolean();
        var isResponse = rule.TryGetProperty("match_response", out var response) && response.GetBoolean();
        if (isResponse && facts.Asked is null) return false;

        // One of the target's fields is enough, and one of the port's. All others have to fit.
        bool? target = null, port = null;
        var others = true;
        foreach (var field in rule.EnumerateObject())
        {
            bool Any(Func<string, bool> fits) => field.Value.EnumerateArray().Any(value => fits(value.ToString()));
            switch (field.Name)
            {
                case "domain": target = target is true || Any(name => name == facts.Name); break;
                case "domain_suffix": target = target is true || Any(suffix => EndsWith(facts.Name, suffix)); break;
                case "domain_regex": target = target is true || Any(pattern => facts.Name is { } name && Regex.IsMatch(name, pattern, RegexOptions.CultureInvariant)); break;
                case "ip_cidr": target = target is true || Any(range => InRange(facts.Address, range)); break;
                case "ip_is_private": target = target is true || IsPrivate(facts.Address); break;
                // Rules for names compare a list with the name, unless they look at an answer.
                case "rule_set": target = target is true || Any(list => IsInList(outside.Lists[list], facts with { Address = facts.Question is null || isResponse ? facts.Address : null })); break;
                case "port": port = port is true || Any(number => number == facts.Port.ToString(CultureInfo.InvariantCulture)); break;
                case "port_range": port = port is true || Any(range => range.EndsWith(':') && facts.Port >= int.Parse(range[..^1], CultureInfo.InvariantCulture)); break;
                case "inbound": others &= Any(way => way == facts.Inbound); break;
                case "network": others &= Any(protocol => protocol == facts.Protocol); break;
                case "process_path": others &= Any(path => path == facts.Program); break;
                case "process_path_regex": others &= Any(pattern => facts.Program is { } program && Regex.IsMatch(program, pattern, RegexOptions.CultureInvariant)); break;
                case "user_id": others &= Any(user => user == facts.User?.ToString(CultureInfo.InvariantCulture)); break;
                case "query_type": others &= Any(type => type == facts.Question); break;
                case "clash_mode": others &= field.Value.GetString() == "ready" && TorReady; break;
                case "response_rcode": others &= field.Value.GetString() == facts.Rcode; break;
                case "rules": others &= rule.GetProperty("mode").GetString() == "and" && field.Value.EnumerateArray().All(part => Fits(part, facts)); break;
                case "invert" or "match_response" or "type" or "mode": break;
                case "action" or "outbound" or "server" or "rewrite_ttl" or "rcode" or "no_drop" or "sniffer" or "timeout": break;
                default: throw new InvalidOperationException($"No such field: {field.Name}");
            }
        }

        return (others && target is not false && port is not false) != turned;
    }

    private static bool IsInList(string[] list, Facts facts) => list.Any(entry => entry.Contains('/', StringComparison.Ordinal) ? InRange(facts.Address, entry) : EndsWith(facts.Name, entry));

    /// <summary>With a dot in front only what is below the name, without one also the name itself.</summary>
    private static bool EndsWith(string? name, string suffix) =>
        name is not null && (suffix.StartsWith('.') ? name.EndsWith(suffix, StringComparison.Ordinal) : name == suffix || name.EndsWith("." + suffix, StringComparison.Ordinal));

    private static bool InRange(string? address, string range)
    {
        if (address is null) return false;
        var parts = range.Split('/');
        var start = IPAddress.Parse(parts[0]);
        var bits = parts.Length > 1 ? int.Parse(parts[1], CultureInfo.InvariantCulture) : start.GetAddressBytes().Length * 8;
        return new IPNetwork(start, bits).Contains(IPAddress.Parse(address));
    }

    /// <summary>All that sing-box calls "not public", also "no address at all".</summary>
    private static bool IsPrivate(string? address) =>
        ((string[])["0.0.0.0/32", "::/128", "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "169.254.0.0/16", "127.0.0.0/8", "224.0.0.0/4", "fc00::/7", "fe80::/10", "ff00::/8", "::1/128"]).Any(range => InRange(address, range));

    /// <summary>What sing-box knows. Everything can be missing.</summary>
    private sealed record Facts(string? Program)
    {
        public string Inbound { get; init; } = "tun-in";
        public string? Question { get; init; }
        public string? Name { get; init; }
        public string? Address { get; init; }
        public string? Protocol { get; init; }
        public int Port { get; init; }
        public int? User { get; init; }

        /// <summary>The server that was asked by an "evaluate" before, and its answer.</summary>
        public string? Asked { get; init; }
        public string? Rcode { get; init; }
    }
}
