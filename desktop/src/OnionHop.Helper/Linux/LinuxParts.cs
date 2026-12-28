using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using OnionHop.Tunnel;

namespace OnionHop.Helper.Linux;

/// <summary>What the helper and its watcher work with. Both look at the same places.</summary>
[SupportedOSPlatform("linux")]
internal sealed class LinuxParts
{
    /// <summary>Is there if the kernel has IPv6, also when it is switched off.</summary>
    private const string Ipv6InKernel = "/proc/net/if_inet6";

    /// <param name="self">The file of this helper.</param>
    /// <param name="places">Where everything lies.</param>
    public LinuxParts(string self, LinuxFolders places)
    {
        var tools = new LinuxTools();
        IReadOnlyList<IFirewall> firewalls = [new NftFirewall(tools), new IptablesFirewall(tools, File.Exists(Ipv6InKernel))];
        var computer = new LinuxComputer(self, places, tools, firewalls);
        Folder = new HelperFolder(places.HelperData, computer, TimeProvider.System);
        Core = CoreFor(Path.GetDirectoryName(self)!, places, computer);
        Block = new LinuxBlock(firewalls, places.BlockNote, () => Folder.IsMine);
        System = new SystemParts(computer, Block, new LinuxPrograms(), Firewall: null, TimeProvider.System);
        CleanUp = new CleanUp(Folder, Core, computer, TimeProvider.System);
    }

    public SystemParts System { get; }

    public HelperFolder Folder { get; }

    public CoreFolder Core { get; }

    public LinuxBlock Block { get; }

    public CleanUp CleanUp { get; }

    /// <param name="source">Holds the folder with the tunnel program as it has come with OnionHop.</param>
    /// <param name="places">Where everything lies.</param>
    /// <param name="computer">Protects the folders.</param>
    public static CoreFolder CoreFor(string source, LinuxFolders places, IComputer computer)
    {
        var programs = TrustedPrograms.Of(SystemInVersions);
        var beside = Path.Combine(source, TrustedPrograms.Folder.TrimEnd('/'));
        return source == places.Package
            ? new CoreFolder(source, beside, beside, programs, LinuxFolders.TunnelProgramName, computer)
            : new CoreFolder(places.Core, ProtectedFolders.ThisVersion, beside, programs, LinuxFolders.TunnelProgramName, computer);
    }

    private static string SystemInVersions => RuntimeInformation.ProcessArchitecture switch
    {
        Architecture.X64 => "linux-x64",
        Architecture.Arm64 => "linux-arm64",
        _ => "linux-arm",
    };
}
