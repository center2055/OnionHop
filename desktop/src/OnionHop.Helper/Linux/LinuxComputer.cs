using System.Net;
using System.Net.Sockets;
using System.Runtime.Versioning;
using OnionHop.Tunnel;
using OnionHop.Tunnel.SingBox;

namespace OnionHop.Helper.Linux;

[SupportedOSPlatform("linux")]
internal sealed class LinuxComputer : IComputer
{
    private const UnixFileMode OnlyRoot = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>They can open a file whose name they know, and not see what else is there.</summary>
    private const UnixFileMode OthersPassThrough = OnlyRoot | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;

    private const UnixFileMode OthersRead = OthersPassThrough | UnixFileMode.GroupRead | UnixFileMode.OtherRead;

    private static readonly TimeSpan EndLimit = TimeSpan.FromSeconds(2);

    private readonly string _self;
    private readonly LinuxFolders _places;
    private readonly LinuxNames _names;
    private readonly LinuxTunnelRules _rules;

    /// <param name="self">The file of this helper. It gives the tunnel program its sign: <see cref="SignedStart"/>.</param>
    /// <param name="places">Where OnionHop puts its programs.</param>
    /// <param name="tools">Start the small programs of the system.</param>
    /// <param name="firewalls">The better one first.</param>
    public LinuxComputer(string self, LinuxFolders places, ILinuxTools tools, IReadOnlyList<IFirewall> firewalls)
    {
        (_self, _places) = (self, places);
        _names = new LinuxNames(tools, () => LinuxProcesses.HasOneNamed(LinuxNames.Resolved));
        _rules = new LinuxTunnelRules(tools, _names, firewalls);
    }

    public TunnelSystem System => TunnelSystem.Linux;

    public bool HasRulesBeforeStart => true;

    public string? WhyNoTunnel => LinuxRights.WhyNoTunnel(File.ReadAllText("/proc/self/status")) ?? _rules.WhyNoTunnel;

    public void ProtectFolder(string path, bool othersMayRead)
    {
        // Each folder above with the ordinary rights, whatever this process gives to new files.
        foreach (var folder in RootFolder.WithParents(path).Reverse().Where(folder => !Directory.Exists(folder)))
        {
            Directory.CreateDirectory(folder);
            File.SetUnixFileMode(folder, OthersRead);
        }

        if (RootFolder.ProblemOf(path) is { } problem) throw new IOException(problem);
        File.SetUnixFileMode(path, othersMayRead ? OthersRead : OthersPassThrough);
    }

    /// <summary>Only Windows has two names for one file.</summary>
    public string? ShortPath(string path) => null;

    /// <summary>Its checksum was right a moment ago. In a folder of somebody else that says nothing about now.</summary>
    public ICoreProcess Start(string program, IReadOnlyList<string> arguments, string folder, Action<string> line) => RootFolder.ProblemOf(program) is { } problem
        ? throw new HelperException(HelperProblem.CoreNotTrusted, problem)
        : new ChildProgram(_self, SignedStart.Line(program, arguments), folder, line, LinuxTools.Variables);

    /// <summary>Also those of the other kind of package: only one tunnel can stand on a computer.</summary>
    public void EndPrograms(string coreFolder, string name)
    {
        LinuxTools.EndForgotten();
        string[] folders = [coreFolder, _places.Core, _places.Package];
        foreach (var process in Processes.OfFile(file => Path.GetFileName(file) == name && folders.Contains(Path.GetDirectoryName(Path.GetDirectoryName(file)))))
        {
            using (process)
            {
                process.Kill();

                // It has no file any more when it has ended. Its number can stay for ever in a container.
                var id = process.Id;
                if (!SpinWait.SpinUntil(() => Processes.FileOf(id) is null, EndLimit)) throw new IOException($"{name} does not end.");
            }
        }
    }

    public bool HasAdapter(string name) => Directory.Exists($"/sys/class/net/{name}");

    /// <summary>Linux removes an adapter together with its program.</summary>
    public Task RemoveOldAdaptersAsync(CancellationToken cancel) => Task.CompletedTask;

    /// <summary>The app looks for them only on Windows.</summary>
    public Task RemoveOldRulesAsync(CancellationToken cancel) => Task.CompletedTask;

    public async Task<IReadOnlyList<IPAddress>> LookUpAsync(string name, CancellationToken cancel)
    {
        _names.Forget();
        try
        {
            return await Dns.GetHostAddressesAsync(name, AddressFamily.InterNetwork, cancel).ConfigureAwait(false);
        }
        catch (SocketException)
        {
            return [];
        }
    }

    public Task AddRulesAsync(bool onlySomeApps, CancellationToken cancel)
    {
        _rules.Add(onlySomeApps);
        return Task.CompletedTask;
    }

    public bool KeepRules(bool onlySomeApps) => _rules.Keep(onlySomeApps);

    public Task RemoveRulesAsync(CancellationToken cancel)
    {
        _rules.Remove();
        return Task.CompletedTask;
    }

    public void SetSearchDomains(string adapter, IReadOnlyList<string> domains) => _names.AskTunnel(adapter, domains);

    public Task<HttpStatusCode> SendAsync(HttpRequestMessage request, CancellationToken cancel) => LocalRequest.SendAsync(request, EndLimit, cancel);
}
