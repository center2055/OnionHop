using System.Collections.Immutable;

namespace OnionHop.Tunnel;

/// <summary>
/// Where on Linux the programs lie that run as root. Nobody else can write there. App, helper and packages have to agree
/// about it.
/// </summary>
/// <param name="Root">The top of the file system. The parameter is for tests.</param>
public sealed record LinuxFolders(string Root)
{
    public const string HelperName = "OnionHopHelper";
    public const string TunnelProgramName = "sing-box";

    /// <summary>The name of the process that waits for the end of the helper and cleans up if that was no good one.</summary>
    public const string WatcherName = "OnionHopWatch";

    public static LinuxFolders OfThisComputer { get; } = new("/");

    /// <summary>Where the programs of the system lie. Nobody but root can put something there. The last one is where NixOS has everything.</summary>
    public static ImmutableArray<string> OfTools { get; } = ["/usr/sbin", "/usr/bin", "/sbin", "/bin", "/run/current-system/sw/bin"];

    /// <summary>Whether the block can work here. Many containers and small systems have neither of the two.</summary>
    public static bool HasFirewallTool => ToolNamed("nft") is not null || ToolNamed("iptables") is not null;

    public static string? ToolNamed(string name) => OfTools.Select(folder => Path.Combine(folder, name)).FirstOrDefault(File.Exists);

    /// <summary>The whole program, if a DEB or RPM package has brought it. Then nothing is copied.</summary>
    public string Package => Path.Combine(Root, "usr/lib/onionhop");

    /// <summary>One folder for each version of OnionHop, for the AppImage and the archives.</summary>
    public string Core => Path.Combine(Root, "var/lib/onionhop/core");

    public string CoreOfThisVersion => Path.Combine(Core, ProtectedFolders.ThisVersion.ToString());

    /// <summary>Where Tor works if root has started OnionHop in the home folder of somebody else.</summary>
    public string DataOfRoot => Path.Combine(Root, "var/lib/onionhop/root");

    /// <summary>Gone after a restart of the computer, like everything that the helper changes in the system.</summary>
    private string Data => Path.Combine(Root, "run/onionhop");

    /// <summary>The journal, and the configuration of the tunnel. Everybody can see whether the journal is there, and nobody can read it.</summary>
    public string HelperData => Path.Combine(Data, "helper");

    public string Journal => Path.Combine(HelperData, "journal.txt");

    /// <summary>Is there for as long as the block stands, because only root can ask the firewall. Everybody can read it.</summary>
    public string BlockNote => Path.Combine(Data, "block.json");
}
