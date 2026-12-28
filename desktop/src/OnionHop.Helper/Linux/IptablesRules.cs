using OnionHop.Tunnel;
using OnionHop.Tunnel.SingBox;

namespace OnionHop.Helper.Linux;

/// <summary>
/// The same rules for systems without nftables, each in chains of our own. What is allowed goes back to the rules of others
/// and is not simply accepted, so a port that another firewall has closed stays closed.
/// </summary>
internal static class IptablesRules
{
    public const string BlockChain = "ONIONHOP_BLOCK";
    public const string ForwardChain = "ONIONHOP_FWD";
    public const string NamesChain = "ONIONHOP_NAMES";

    private static readonly string Sign = $"-m owner --gid-owner {LinuxNumbers.Ours} -j RETURN";

    /// <inheritdoc cref="NftRules.Block"/>
    /// <param name="ipv6">The rules of each version stand in a file of their own.</param>
    /// <param name="allowLocalNetwork">Devices at home, but never their ports for names.</param>
    /// <param name="jumps">Those that lead into these chains now, as the tool lists them. They are replaced in the same step.</param>
    public static string Block(bool ipv6, bool allowLocalNetwork, IReadOnlyList<string> jumps)
    {
        IReadOnlyList<string> both = [.. Errors(ipv6), .. allowLocalNetwork ? [.. NamePorts(ipv6), .. MadeUp(ipv6), .. Home(ipv6)] : Array.Empty<string>(), .. Refuse(ipv6, "")];
        return Table(
            [BlockChain, ForwardChain],
            [
                .. Removing(jumps),
                .. In(BlockChain,
                [
                    "-o lo -j RETURN",
                    $"-o {CleanUp.AdapterName} -j RETURN",
                    $"-s {MadeUpAddresses.TunnelRanges[ipv6 ? 1 : 0]} -j DROP",
                    Sign,
                    ipv6 ? "-p udp -m udp --sport 546 --dport 547 -j RETURN" : "-p udp -m udp --sport 68 --dport 67 -j RETURN",
                    .. Neighbours(ipv6),
                    .. both,
                ]),
                .. In(ForwardChain, [$"-o {CleanUp.AdapterName} -j RETURN", $"-i {CleanUp.AdapterName} -j RETURN", .. both]),
                $"-I OUTPUT 1 -j {BlockChain}",
                $"-I FORWARD 1 -j {ForwardChain}",
            ]);
    }

    /// <inheritdoc cref="NftRules.Names"/>
    /// <param name="ipv6">The rules of each version stand in a file of their own.</param>
    /// <param name="jumps">Those that lead into this chain now, as the tool lists them. They are replaced in the same step.</param>
    public static string Names(bool ipv6, IReadOnlyList<string> jumps) => Table(
        [NamesChain],
        [
            .. Removing(jumps),
            .. In(NamesChain, ["-o lo -j RETURN", $"-o {CleanUp.AdapterName} -j RETURN", Sign, .. Refuse(ipv6, "--dport 53 ")]),
            $"-I OUTPUT 1 -j {NamesChain}",
        ]);

    public static string Without(IReadOnlyList<string> chains, IReadOnlyList<string> jumps) =>
        Table(chains, [.. Removing(jumps), .. chains.Select(chain => $"-F {chain}"), .. chains.Select(chain => $"-X {chain}")]);

    /// <summary>What the tool lists as "-A CHAIN rule" goes away with "-D CHAIN rule".</summary>
    private static IEnumerable<string> Removing(IEnumerable<string> rules) => rules.Select(rule => "-D" + rule["-A".Length..]);

    private static IEnumerable<string> In(string chain, IEnumerable<string> rules) => rules.Select(rule => $"-A {chain} {rule}");

    /// <summary>A chain with a colon is made, or emptied if it is there.</summary>
    private static string Table(IEnumerable<string> chains, IEnumerable<string> lines) =>
        string.Join('\n', ["*filter", .. chains.Select(chain => $":{chain} - [0:0]"), .. lines, "COMMIT", ""]);

    private static string[] Errors(bool ipv6) =>
        [ipv6 ? "-p ipv6-icmp -m icmp6 --icmpv6-type port-unreachable -j DROP" : "-p icmp -m icmp --icmp-type port-unreachable -j DROP"];

    private static string[] NamePorts(bool ipv6) =>
    [
        "-p tcp -m multiport --dports 53,853 -j REJECT --reject-with tcp-reset",
        $"-p udp -m multiport --dports 53,853 -j REJECT --reject-with {Prohibited(ipv6)}",
    ];

    private static IEnumerable<string> MadeUp(bool ipv6) => !ipv6 ? [] : ((string[])[MadeUpAddresses.AllRanges[1], MadeUpAddresses.TunnelRanges[1]]).SelectMany(range => (string[])
    [
        $"-d {range} -p tcp -j REJECT --reject-with tcp-reset",
        $"-d {range} -j REJECT --reject-with {Prohibited(ipv6)}",
    ]);

    private static IEnumerable<string> Home(bool ipv6) => (ipv6 ? HomeNetworks.V6 : HomeNetworks.V4).Select(network => $"-d {network} -j RETURN");

    /// <summary>The question for a router, the question for a neighbour and its answer, and the search for groups.</summary>
    private static IEnumerable<string> Neighbours(bool ipv6) => !ipv6 ? [] : ((int[])[133, 135, 136, 143]).Select(type => $"-p ipv6-icmp -m icmp6 --icmpv6-type {type} -j RETURN");

    private static string[] Refuse(bool ipv6, string port) =>
    [
        $"-p tcp {port}-j REJECT --reject-with tcp-reset",
        $"{(port.Length > 0 ? $"-p udp {port}" : "")}-j REJECT --reject-with {Prohibited(ipv6)}",
    ];

    private static string Prohibited(bool ipv6) => ipv6 ? "icmp6-adm-prohibited" : "icmp-admin-prohibited";
}
