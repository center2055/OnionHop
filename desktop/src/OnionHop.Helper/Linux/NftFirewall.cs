using OnionHop.Tunnel;

namespace OnionHop.Helper.Linux;

/// <summary>nftables, which every distribution of today has.</summary>
internal sealed class NftFirewall(ILinuxTools tools) : IFirewall
{
    public const string Tool = "nft";

    /// <summary>Lets it tell every change until it is ended.</summary>
    public const string Monitor = "monitor";

    public string Name => "nftables";

    public bool Works() => tools.Run(Tool, ["list", "tables"]) is { ExitCode: 0 };

    public void PutBlock(bool allowLocalNetwork) => Load(NftRules.Block(allowLocalNetwork));

    public BlockListing? ReadBlock()
    {
        if (!tools.Do(Tool, ["list", "tables"]).Contains(NftRules.BlockTable, StringComparison.Ordinal)) return null;
        var text = tools.Do(Tool, ["list", "table", "inet", NftRules.BlockTable]);
        return new(text,
        [
            .. Closes("output") ? [] : (string[])["The rules for what leaves this computer are gone."],
            .. Closes("forward") ? [] : (string[])["The rules for what this computer passes on are gone."],
            .. text.Contains($"skgid {LinuxNumbers.Ours}", StringComparison.Ordinal) ? [] : (string[])["The rule for the tunnel program is gone."],
        ]);

        bool Closes(string hook) => text.Split('\n').Any(line => line.Contains($"hook {hook} ", StringComparison.Ordinal) && line.Contains("policy drop", StringComparison.Ordinal));
    }

    public void RemoveBlock() => Load(NftRules.Without(NftRules.BlockTable));

    public bool PutTunnelRules(bool onlySomeApps)
    {
        Load(NftRules.Names + (onlySomeApps ? NftRules.Catch : NftRules.Without(NftRules.CatchTable)));
        return true;
    }

    public bool HasTunnelRules(bool onlySomeApps)
    {
        var tables = tools.Do(Tool, ["list", "tables"]);
        return tables.Contains(NftRules.NamesTable, StringComparison.Ordinal) && (!onlySomeApps || tables.Contains(NftRules.CatchTable, StringComparison.Ordinal));
    }

    public void RemoveTunnelRules() => Load(NftRules.Without(NftRules.NamesTable) + NftRules.Without(NftRules.CatchTable));

    /// <summary>It took 9 milliseconds until the block was back after somebody had emptied all of nftables (E2).</summary>
    public IDisposable? Watch(Action touched) => tools.Follow(Tool, [Monitor], line =>
    {
        if (line.Contains(NftRules.BlockTable, StringComparison.Ordinal)) touched();
    });

    private void Load(string rules) => tools.Do(Tool, ["-f", "-"], rules);
}
