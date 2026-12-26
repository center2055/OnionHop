namespace OnionHop.Tunnel.SingBox;

/// <summary>What the plan does not say, because only the helper knows it about the computer it runs on.</summary>
public sealed record TunnelEnvironment(
    TunnelSystem System,
    string InterfaceName,
    // Where the helper puts the site lists of the plan. Only administrators can write there.
    string ListFolder,
    // Windows: the short 8.3 form of every chosen file and folder that has one. A program can also be started by that path,
    // and the tunnel program then sees nothing else.
    IReadOnlyDictionary<string, string> ShortPaths,
    // Linux: the sign on the tunnel program's own packets, by which rules of the firewall know them. Null: no such rules.
    int? Mark,
    TorReadySwitch TorReady)
{
    /// <summary>The file in which the tunnel program looks for a site list.</summary>
    public string ListFile(string name) => $"{ListFolder}{(System == TunnelSystem.Windows ? '\\' : '/')}{name}.srs";
}

public enum TunnelSystem
{
    Windows,
    Linux,
    MacOS,
}
