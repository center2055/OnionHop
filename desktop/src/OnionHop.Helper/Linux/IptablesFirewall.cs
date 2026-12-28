namespace OnionHop.Helper.Linux;

/// <summary>iptables, for older systems that have no nftables. It needs the same rules twice, once for each IP version.</summary>
/// <param name="tools">Start its programs.</param>
/// <param name="hasIpv6">A computer whose kernel has no IPv6 has nothing to close there, and the tool for it fails.</param>
internal sealed class IptablesFirewall(ILinuxTools tools, bool hasIpv6) : IFirewall
{
    private const string Output = "OUTPUT", Forward = "FORWARD";

    /// <summary>It waits for so many seconds for others who change the rules right now.</summary>
    private static readonly string[] Patient = ["-w", "5"];

    private static readonly string[] Chains = [Output, Forward, IptablesRules.BlockChain, IptablesRules.ForwardChain];

    public string Name => "iptables";

    private readonly bool[] _versions = hasIpv6 ? [false, true] : [false];

    public bool Works() => _versions.All(ipv6 => tools.Run(Tool(ipv6), [.. Patient, "-S", Output]) is { ExitCode: 0 });

    public void PutBlock(bool allowLocalNetwork)
    {
        foreach (var ipv6 in _versions) Load(ipv6, IptablesRules.Block(ipv6, allowLocalNetwork, Jumps(ipv6, IptablesRules.BlockChain, IptablesRules.ForwardChain)));
    }

    public BlockListing? ReadBlock()
    {
        var text = new List<string>();
        var problems = new List<string>();
        var isAnything = false;
        foreach (var ipv6 in _versions)
        {
            var rules = Chains.ToDictionary(chain => chain, chain => Rules(ipv6, chain));
            isAnything |= Chains.Any(chain => rules[chain].Any(rule => IsOurs(rule)));
            foreach (var (from, to) in ((string, string)[])[(Output, IptablesRules.BlockChain), (Forward, IptablesRules.ForwardChain)])
            {
                // Whoever stands before it can let something out.
                if (rules[from] is not [var first, ..] || first != $"-A {from} -j {to}") problems.Add($"{Tool(ipv6)}: the block does not come first in {from}.");
                if (rules[to].Count == 0) problems.Add($"{Tool(ipv6)}: {to} is empty.");
                text.AddRange([$"{Tool(ipv6)} {to}", .. rules[to]]);
            }
        }

        return isAnything ? new(string.Join('\n', text), problems) : null;
    }

    public void RemoveBlock() => Remove(IptablesRules.BlockChain, IptablesRules.ForwardChain);

    public bool PutTunnelRules(bool onlySomeApps)
    {
        foreach (var ipv6 in _versions) Load(ipv6, IptablesRules.Names(ipv6, Jumps(ipv6, IptablesRules.NamesChain)));
        return !onlySomeApps;
    }

    public bool HasTunnelRules(bool onlySomeApps) => _versions.All(ipv6 => Jumps(ipv6, IptablesRules.NamesChain).Count > 0);

    public void RemoveTunnelRules() => Remove(IptablesRules.NamesChain);

    public IDisposable? Watch(Action touched) => null;

    private static bool IsOurs(string rule) => rule.Contains(IptablesRules.BlockChain, StringComparison.Ordinal) || rule.Contains(IptablesRules.ForwardChain, StringComparison.Ordinal);

    private static string Tool(bool ipv6) => ipv6 ? "ip6tables" : "iptables";

    private void Remove(params string[] chains)
    {
        foreach (var ipv6 in _versions)
        {
            var jumps = Jumps(ipv6, chains);
            if (jumps.Count > 0 || chains.Any(chain => tools.Run(Tool(ipv6), [.. Patient, "-S", chain]) is { ExitCode: 0 })) Load(ipv6, IptablesRules.Without(chains, jumps));
        }
    }

    /// <summary>The rules that lead into these chains, also several that are the same.</summary>
    private IReadOnlyList<string> Jumps(bool ipv6, params string[] chains) =>
        [.. ((string[])[Output, Forward]).SelectMany(from => Rules(ipv6, from)).Where(rule => chains.Any(chain => rule.EndsWith($" -j {chain}", StringComparison.Ordinal)))];

    /// <summary>One of our own chains can be missing, one of the system cannot.</summary>
    private IReadOnlyList<string> Rules(bool ipv6, string chain)
    {
        string[] arguments = [.. Patient, "-S", chain];
        var said = chain is Output or Forward ? tools.Do(Tool(ipv6), arguments) : tools.Run(Tool(ipv6), arguments) is { ExitCode: 0 } answer ? answer.Output : "";
        return [.. said.Split('\n', StringSplitOptions.TrimEntries).Where(line => line.StartsWith("-A ", StringComparison.Ordinal))];
    }

    private void Load(bool ipv6, string rules) => tools.Do($"{Tool(ipv6)}-restore", ["--noflush", .. Patient], rules);
}
