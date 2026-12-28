using System.Text.RegularExpressions;
using OnionHop.Helper.Linux;
using OnionHop.Tests.Fakes;

namespace OnionHop.Tests.Helper.Linux;

/// <summary>nft, iptables, ip and resolvectl in memory: they keep what they are told and list it as the real ones do.</summary>
internal sealed partial class FakeTools : ILinuxTools
{
    private readonly List<(string Tool, Action<string> Line, FollowedTool Until)> _followed = [];

    public CallLog Calls { get; } = new();

    /// <summary>Those that are not installed.</summary>
    public HashSet<string> Missing { get; } = [];

    /// <summary>Those that are there and say no, as in a container without the right for it.</summary>
    public HashSet<string> Refusing { get; } = [];

    /// <summary>Just before nftables loads some.</summary>
    public Action BeforeRules { get; set; } = () => { };

    /// <summary>The tables of nftables, each with its rules.</summary>
    public Dictionary<string, string> Tables { get; } = [];

    /// <summary>The chains of iptables and ip6tables, such as "ip6tables OUTPUT".</summary>
    public Dictionary<string, List<string>> Chains { get; } = new()
    {
        ["iptables OUTPUT"] = [],
        ["iptables FORWARD"] = [],
        ["ip6tables OUTPUT"] = [],
        ["ip6tables FORWARD"] = [],
    };

    /// <summary>The rules for routes, such as "-4 7711: from all lookup 77110".</summary>
    public List<string> RouteRules { get; } = ["-4 0: from all lookup local", "-4 32766: from all lookup main", "-6 0: from all lookup local", "-6 32766: from all lookup main"];

    public int Followed => _followed.Count(followed => !followed.Until.IsOver);

    public ToolAnswer? Run(string tool, IReadOnlyList<string> arguments, string input = "")
    {
        if (Missing.Contains(tool)) return null;
        Calls.Add($"{tool} {string.Join(' ', arguments)}");
        if (Refusing.Contains(tool)) return No("Operation not permitted (you must be root)");
        return tool switch
        {
            "nft" => Nft(arguments, input),
            "iptables" or "ip6tables" => List($"{tool} {arguments[^1]}"),
            "iptables-restore" or "ip6tables-restore" => Restore(tool[..^"-restore".Length], input),
            "ip" => Ip(arguments),
            _ => Good(""),
        };
    }

    public IDisposable? Follow(string tool, IReadOnlyList<string> arguments, Action<string> line)
    {
        if (Missing.Contains(tool)) return null;
        var until = new FollowedTool();
        _followed.Add((tool, line, until));
        return until;
    }

    /// <summary>As the service of nftables does when it starts, and "nft monitor" tells of it.</summary>
    public void EmptyNftables()
    {
        var gone = Tables.Keys.ToList();
        Tables.Clear();
        foreach (var table in gone) Tell($"delete table inet {table}");
    }

    public void Tell(string line)
    {
        foreach (var followed in _followed.Where(followed => !followed.Until.IsOver).ToList()) followed.Line(line);
    }

    private static ToolAnswer Good(string output) => new(0, output, "");

    private static ToolAnswer No(string error) => new(1, "", error);

    private ToolAnswer Nft(IReadOnlyList<string> arguments, string input)
    {
        if (arguments is ["list", "tables"]) return Good(string.Concat(Tables.Keys.Select(table => $"table inet {table}\n")));
        if (arguments is ["list", "table", "inet", var wanted]) return Tables.TryGetValue(wanted, out var rules) ? Good($"table inet {wanted} {{\n{rules}\n}}\n") : No("No such file or directory");
        Assert.Equal(["-f", "-"], arguments);
        BeforeRules();
        foreach (Match command in NftCommand().Matches(input))
        {
            var table = command.Groups["table"].Value;
            if (command.Groups["delete"].Success) Assert.True(Tables.Remove(table), $"There is no {table} to delete.");
            else if (command.Groups["rules"].Success) Tables[table] = command.Groups["rules"].Value;
            else Tables.TryAdd(table, "");
        }

        return Good("");
    }

    private ToolAnswer List(string chain) => Chains.TryGetValue(chain, out var rules)
        ? Good(string.Concat(rules.Prepend($"-N {chain.Split(' ')[1]}").Select(rule => rule + "\n")))
        : No("iptables: No chain/target/match by that name.");

    private ToolAnswer Restore(string tool, string input)
    {
        foreach (var line in input.Split('\n').Where(line => line.Length > 0 && line[0] is ':' or '-'))
        {
            var words = line.Split(' ');
            var chain = $"{tool} {(line[0] == ':' ? words[0][1..] : words[1])}";
            var rule = string.Join(' ', words.Skip(2));
            switch (words[0])
            {
                case "-A":
                    Chains[chain].Add(line);
                    break;
                case "-I":
                    Chains[chain].Insert(0, $"-A {words[1]} {string.Join(' ', words.Skip(3))}");
                    break;
                case "-D":
                    Assert.True(Chains[chain].Remove($"-A {words[1]} {rule}"), $"There is no such rule: {line}");
                    break;
                case "-X":
                    Assert.True(Chains[chain].Count == 0 && Chains.Remove(chain), $"{chain} is not empty.");
                    break;
                default:
                    Chains[chain] = [];
                    break;
            }
        }

        return Good("");
    }

    private ToolAnswer Ip(IReadOnlyList<string> arguments)
    {
        var (version, what) = (arguments[0], arguments[2]);
        if (what == "show") return Good(string.Concat(RouteRules.Where(rule => rule.StartsWith(version, StringComparison.Ordinal)).Select(rule => rule[3..] + "\n")));
        var number = $"{version} {arguments[4]}:";
        if (what == "add") RouteRules.Add($"{number} from all {string.Join(' ', arguments.Skip(5))}");
        else if (RouteRules.Find(rule => rule.StartsWith(number, StringComparison.Ordinal)) is { } found) RouteRules.Remove(found);
        else return No("RTNETLINK answers: No such file or directory");
        return Good("");
    }

    [GeneratedRegex(@"^(?<delete>delete )?table inet (?<table>\w+)( \{\n(?<rules>.*?)\n\})?$", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex NftCommand();

    private sealed class FollowedTool : IDisposable
    {
        public bool IsOver { get; private set; }

        public void Dispose() => IsOver = true;
    }
}
