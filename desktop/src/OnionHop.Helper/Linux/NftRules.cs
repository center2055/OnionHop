using OnionHop.Tunnel;
using OnionHop.Tunnel.SingBox;

namespace OnionHop.Helper.Linux;

/// <summary>
/// The rules for nftables, each in a table of our own, so that nothing of another firewall is ever changed. Measured in E1
/// (names), E2 (block) and E5 (some apps).
/// </summary>
internal static class NftRules
{
    public const string BlockTable = "onionhop_block";
    public const string NamesTable = "onionhop_names";
    public const string CatchTable = "onionhop_catch";

    private static readonly string Sign = $"meta skgid {LinuxNumbers.Ours}";
    private static readonly string Tunnel4 = MadeUpAddresses.TunnelRanges[0];
    private static readonly string Tunnel6 = MadeUpAddresses.TunnelRanges[1];

    /// <summary>
    /// Nothing leaves this computer but through the tunnel, or from the tunnel program itself. That has a sign that no user
    /// can give himself. The last place in the row of rules, so that nobody rewrites an address after it.
    /// </summary>
    /// <param name="allowLocalNetwork">Devices at home, but never their ports for names.</param>
    public static string Block(bool allowLocalNetwork)
    {
        // Such an address means something only in the tunnel, although it looks like one at home.
        var home = !allowLocalNetwork ? "" : $$"""
                meta l4proto { tcp, udp } th dport { 53, 853 } jump refuse
                ip6 daddr { {{MadeUpAddresses.AllRanges[1]}}, {{Tunnel6}} } jump refuse
                ip daddr { {{string.Join(", ", HomeNetworks.V4)}} } accept
                ip6 daddr { {{string.Join(", ", HomeNetworks.V6)}} } accept
            """;

        // The error messages of the kernel hold the packet that they answer, and with it the name that was asked for.
        const string errors = """
                icmp type destination-unreachable icmp code port-unreachable drop
                icmpv6 type destination-unreachable icmpv6 code port-unreachable drop
            """;
        return Replaced(BlockTable, $$"""
              chain refuse {
                meta l4proto tcp reject with tcp reset
                reject with icmpx admin-prohibited
              }
              chain out {
                type filter hook output priority 100; policy drop;
                oifname { "lo", "{{CleanUp.AdapterName}}" } accept
                ip saddr {{Tunnel4}} drop
                ip6 saddr {{Tunnel6}} drop
                {{Sign}} accept
                udp sport 68 udp dport 67 accept
                udp sport 546 udp dport 547 accept
                icmpv6 type { nd-router-solicit, nd-neighbor-solicit, nd-neighbor-advert, mld2-listener-report } accept
            {{errors}}
            {{home}}
                jump refuse
              }
              chain through {
                type filter hook forward priority 100; policy drop;
                oifname "{{CleanUp.AdapterName}}" accept
                iifname "{{CleanUp.AdapterName}}" accept
            {{errors}}
            {{home}}
                jump refuse
              }
            """);
    }

    /// <summary>
    /// Without the block: a question for a name never gets past the tunnel, whichever program or service of the system sends
    /// it. The tunnel program answers it instead.
    /// </summary>
    public static string Names { get; } = Replaced(NamesTable, $$"""
          chain out {
            type filter hook output priority 0; policy accept;
            oifname { "lo", "{{CleanUp.AdapterName}}" } accept
            {{Sign}} accept
            meta l4proto { tcp, udp } th dport 53 reject
          }
        """);

    /// <summary>
    /// For only some apps: a program that ties itself to the address of an adapter gets past the routes. These packets get a
    /// mark that leads them back into the tunnel, and the tunnel program decides about them. One that ties itself to the
    /// adapter itself cannot be caught here.
    /// </summary>
    public static string Catch { get; } = Replaced(CatchTable, $$"""
          chain out {
            type route hook output priority mangle; policy accept;
            {{Sign}} return
            oifname { "lo", "{{CleanUp.AdapterName}}" } return
            ct direction reply return
            fib daddr type { local, broadcast, multicast } return
            ip daddr { 10.0.0.0/8, 172.16.0.0/12, 192.168.0.0/16, 169.254.0.0/16 } return
            ip6 daddr { fc00::/7, fe80::/10 } return
            meta nfproto { ipv4, ipv6 } meta l4proto { tcp, udp } meta mark set {{LinuxNumbers.Ours}}
          }
        """);

    /// <summary>Does nothing if there is none: the first line makes an empty one.</summary>
    public static string Without(string table) => $"table inet {table}\ndelete table inet {table}\n";

    /// <summary>In one step, so there is no moment without the old or the new rules.</summary>
    private static string Replaced(string table, string chains) => $"{Without(table)}table inet {table} {{\n{chains.ReplaceLineEndings("\n")}\n}}\n";
}
