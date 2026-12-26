using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using OnionHop.Tunnel.SingBox;

namespace OnionHop.Helper.Windows;

[SupportedOSPlatform("windows")]
internal sealed class WindowsComputer(TimeProvider time) : IComputer
{
    /// <summary>All rules have this name, so that one call removes them.</summary>
    private const string RuleName = "OnionHop tunnel";

    /// <summary>The names that computers at home shout into their network: mDNS, LLMNR and NetBIOS.</summary>
    private const string NamePorts = "5353,5355,137";

    private static readonly TimeSpan ToolLimit = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan EndLimit = TimeSpan.FromSeconds(2);

    public TunnelSystem System => TunnelSystem.Windows;

    public void ProtectFolder(string path, bool othersMayRead)
    {
        const InheritanceFlags everythingInside = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        var administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var security = new DirectorySecurity();
        security.SetOwner(administrators);

        // Nothing from the folder above: somebody could have changed that one.
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new(administrators, FileSystemRights.FullControl, everythingInside, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, everythingInside, PropagationFlags.None, AccessControlType.Allow));
        if (othersMayRead) security.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), FileSystemRights.ReadAndExecute, everythingInside, PropagationFlags.None, AccessControlType.Allow));

        var folder = new DirectoryInfo(path);
        if (folder.Exists)
        {
            folder.SetAccessControl(security);
            return;
        }

        // The folder above first and with its ordinary rights: together they would both be closed, and a setup that comes
        // later puts the app in there.
        folder.Parent!.Create();
        folder.Create(security);
    }

    public unsafe string? ShortPath(string path)
    {
        // Only on drives of this computer. Asking a share would send the administrator's login to it.
        if (path.Length < 3 || path[1] != ':' || new DriveInfo(path[..1]).DriveType == DriveType.Network) return null;
        var size = Native.GetShortPathName(path, null, 0);
        if (size <= 0) return null;
        var text = new char[size];
        fixed (char* first = text)
        {
            var length = Native.GetShortPathName(path, first, size);
            return length > 0 && length < size ? new string(first, 0, length) : null;
        }
    }

    public ICoreProcess Start(string program, IReadOnlyList<string> arguments, string folder, Action<string> line) => new ChildProgram(program, arguments, folder, line);

    /// <summary>By the full path: many programs bring a tunnel program with the same name.</summary>
    public void EndPrograms(string coreFolder, string name)
    {
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(name)))
        {
            using (process)
            {
                try
                {
                    if (!string.Equals(Path.GetDirectoryName(Path.GetDirectoryName(process.MainModule?.FileName)), coreFolder, StringComparison.OrdinalIgnoreCase)) continue;
                    process.Kill();
                    if (!process.WaitForExit(EndLimit)) throw new IOException($"{name} does not end.");
                }
                catch (Exception error) when (error is Win32Exception or InvalidOperationException)
                {
                    // It has just ended, or it belongs to Windows. Ours can always be read by an administrator.
                }
            }
        }
    }

    public bool HasAdapter(string name) => Adapter(name) is not null;

    /// <summary>
    /// Windows keeps an adapter whose program was ended by force on some computers. It does not count as present any more,
    /// and the list in the registry is the only place that shows it with its name.
    /// </summary>
    public async Task RemoveOldAdaptersAsync(CancellationToken cancel)
    {
        foreach (var device in OldAdapters.OnThisComputer())
        {
            var (exitCode, said) = await RunAsync("pnputil.exe", ["/remove-device", device], cancel).ConfigureAwait(false);
            if (exitCode != 0) throw new IOException($"Windows does not remove an old adapter: {said}");
        }
    }

    public async Task<IReadOnlyList<IPAddress>> LookUpAsync(string name, CancellationToken cancel)
    {
        Native.DnsFlushResolverCache();
        try
        {
            return await Dns.GetHostAddressesAsync(name, AddressFamily.InterNetwork, cancel).ConfigureAwait(false);
        }
        catch (SocketException)
        {
            return [];
        }
    }

    public async Task AddRulesAsync(CancellationToken cancel)
    {
        // Without the first two the firewall throws away the refusals of the tunnel, and a program waits instead of trying
        // another way. The third closes the ways past the tunnel for names without a dot.
        await AddRuleAsync(["dir=in", "action=allow", "protocol=icmpv4:3,any", $"localip={AddressOf(MadeUpAddresses.Tunnel4)}"], cancel).ConfigureAwait(false);
        await AddRuleAsync(["dir=in", "action=allow", "protocol=icmpv6:1,any", $"localip={AddressOf(MadeUpAddresses.Tunnel6)}"], cancel).ConfigureAwait(false);
        await AddRuleAsync(["dir=out", "action=block", "protocol=udp", $"remoteport={NamePorts}"], cancel).ConfigureAwait(false);
    }

    public async Task RemoveRulesAsync(CancellationToken cancel)
    {
        // It says the same for "removed" and "there was none", so the look afterwards counts.
        await FirewallAsync("delete", [], cancel).ConfigureAwait(false);
        var (exitCode, said) = await FirewallAsync("show", [], cancel).ConfigureAwait(false);
        if (exitCode == 0) throw new IOException($"The firewall keeps the rules of the tunnel: {said}");
    }

    public unsafe void SetSearchDomain(string adapter, string? domain)
    {
        var id = Guid.Parse((Adapter(adapter) ?? throw new IOException("The adapter of the tunnel is gone.")).Id);

        // An adapter with the same name gets back what it had before, so "none" has to be said too.
        fixed (char* text = domain ?? "")
        {
            var settings = new Native.DnsSettings { Version = Native.DnsSettingsVersion1, Flags = Native.DnsSettingDomain, Domain = text };
            var error = Native.SetInterfaceDnsSettings(id, &settings);
            if (error != 0) throw new IOException($"Windows does not take the search domain: {new Win32Exception(error).Message}");
        }
    }

    public async Task<HttpStatusCode> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        using var client = new HttpClient(new SocketsHttpHandler { UseProxy = false }) { Timeout = EndLimit };
        try
        {
            using var answer = await client.SendAsync(request, cancel).ConfigureAwait(false);
            return answer.StatusCode;
        }
        catch (Exception error) when (error is HttpRequestException || (error is TaskCanceledException && !cancel.IsCancellationRequested))
        {
            throw new IOException($"The tunnel program does not listen: {error.Message}", error);
        }
    }

    private static NetworkInterface? Adapter(string name) => OldAdapters.Present().FirstOrDefault(adapter => adapter.Name == name);

    private static string AddressOf(string range) => range[..range.IndexOf('/', StringComparison.Ordinal)];

    private async Task AddRuleAsync(IReadOnlyList<string> rule, CancellationToken cancel)
    {
        var (exitCode, said) = await FirewallAsync("add", rule, cancel).ConfigureAwait(false);
        if (exitCode != 0) throw new IOException($"The firewall does not take a rule: {said}");
    }

    private Task<(int ExitCode, string Said)> FirewallAsync(string what, IReadOnlyList<string> rule, CancellationToken cancel) =>
        RunAsync("netsh.exe", ["advfirewall", "firewall", what, "rule", $"name={RuleName}", .. rule], cancel);

    private async Task<(int ExitCode, string Said)> RunAsync(string tool, IReadOnlyList<string> arguments, CancellationToken cancel)
    {
        var said = new List<string>();
        void Add(string line)
        {
            lock (said) said.Add(line.Trim());
        }

        using var process = Start(Path.Combine(Environment.SystemDirectory, tool), arguments, Environment.SystemDirectory, Add);
        try
        {
            return (await process.Ended.WaitAsync(ToolLimit, time, cancel).ConfigureAwait(false), string.Join(' ', said));
        }
        catch (TimeoutException error)
        {
            throw new IOException($"{tool} did not end in time.", error);
        }
        finally
        {
            process.Kill();
        }
    }
}
