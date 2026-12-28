using OnionHop.Core.Computer;
using OnionHop.Core.Log;
using OnionHop.Platform.Linux;
using OnionHop.Platform.Proxy;
using OnionHop.Platform.Windows;
using OnionHop.Tunnel;

namespace OnionHop.Platform;

/// <summary>The real parts of the computer that OnionHop runs on. One for the whole program, for the app and the command line alike.</summary>
public sealed class ThisComputer : IDisposable
{
    private readonly NetworkFacts _network;
    private readonly SystemProxy _systemProxy;

    /// <param name="package">Holds the folders tor and artihop as they come with OnionHop.</param>
    /// <param name="preview">Previews have folders of their own.</param>
    /// <param name="time">The clock.</param>
    /// <param name="log">
    /// Gets every line cleaned. The lines come from Tor, other programs and exceptions, and this is the one place that all of
    /// them pass.
    /// </param>
    public ThisComputer(string package, bool preview, TimeProvider time, Action<string> log)
    {
        var redactor = new Redactor(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        _network = new NetworkFacts(NetworkFacts.ReadAdapters);

        // The proxy belongs to the computer. So also a preview finds what an installed OnionHop has left, and the other way.
        _systemProxy = SystemProxy.OfThisComputer(ProgramsFolder.Of(preview: false), time);
        Parts = new ComputerParts(
            package, ProgramsFolder.Of(preview), _systemProxy, _network, SystemProxy.IsListening, OldVersion.IsOpen, SystemLanguages.Read(),
            Environment.ProcessPath ?? "", RealPath, () => !OperatingSystem.IsLinux() || LinuxFolders.HasFirewallTool, ChildPrograms.TieToUs, time,
            line => log(redactor.Clean(line)));
    }

    public ComputerParts Parts { get; }

    public void Dispose()
    {
        _network.Dispose();
        _systemProxy.Dispose();
    }

    private static string RealPath(string path) => OperatingSystem.IsWindows() ? WindowsFile.RealPath(path) : OperatingSystem.IsLinux() ? LinuxFile.RealPath(path) : path;
}
