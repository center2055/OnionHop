namespace OnionHop.Tunnel;

/// <summary>
/// Windows shows its filters only to administrators. So the helper leaves a sign for as long as a block stands, which the
/// app reads without any rights when it starts. It lies below HKEY_LOCAL_MACHINE, only administrators can write it, and
/// Windows forgets it together with the filters.
/// </summary>
public static class BlockSign
{
    public const string Key = @"SOFTWARE\OnionHopBlock";

    /// <summary>1: the block closes only the chosen programs. 0: everything.</summary>
    public const string OnlyApps = "OnlyApps";
}
