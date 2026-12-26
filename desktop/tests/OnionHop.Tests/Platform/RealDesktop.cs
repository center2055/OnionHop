using System.Net.NetworkInformation;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32;
using OnionHop.Core.Computer;
using OnionHop.Platform.Proxy;
using OnionHop.Platform.Windows;

namespace OnionHop.Tests.Platform;

/// <summary>
/// The proxy setting of the computer that runs the tests, read and changed without the code that is tested. Changing it is
/// allowed only on a computer that is thrown away afterwards.
/// </summary>
internal static class RealDesktop
{
    private const string WindowsKey = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
    private const string MacTool = "/usr/sbin/networksetup";

    private static readonly ToolRunner Tools = new(TimeProvider.System);

    /// <summary>Both have to be there, so that nobody changes a computer of their own by accident.</summary>
    public static bool IsDisposable =>
        Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" && Environment.GetEnvironmentVariable("ONIONHOP_DISPOSABLE_MACHINE") == "1";

    private static bool IsKde => Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") == "KDE";

    private static string KdeVersion => Environment.GetEnvironmentVariable("KDE_SESSION_VERSION")!;

    /// <summary>Everything that belongs to the proxy, to compare it as a whole.</summary>
    public static async Task<string> SettingsAsync()
    {
        if (OperatingSystem.IsWindows()) return ReadRegistry();
        if (!OperatingSystem.IsMacOS())
        {
            var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "kioslaverc");
            return await RunAsync("gsettings", "list-recursively", "org.gnome.system.proxy") + (File.Exists(file) ? await File.ReadAllTextAsync(file) : "");
        }

        var all = new StringBuilder();
        foreach (var service in await MacServicesAsync())
        {
            foreach (var setting in (string[])["webproxy", "securewebproxy", "socksfirewallproxy", "autoproxyurl", "proxyautodiscovery", "proxybypassdomains"])
            {
                all.AppendLine(service).Append(await RunAsync(MacTool, "-get" + setting, service));
            }
        }

        return all.ToString();
    }

    /// <summary>As the user, a company or another program does it.</summary>
    public static async Task SetByHandAsync(ProxyState proxy)
    {
        if (OperatingSystem.IsWindows()) SetRegistry(proxy);
        else if (OperatingSystem.IsMacOS()) await SetMacAsync(proxy);
        else if (IsKde) await SetKdeAsync(proxy);
        else await SetGnomeAsync(proxy);
    }

    /// <summary>The servers that this computer asks for names (3.13).</summary>
    public static string DnsServers() => string.Join(' ', NetworkInterface.GetAllNetworkInterfaces().SelectMany(card => card.GetIPProperties().DnsAddresses));

    private static async Task SetGnomeAsync(ProxyState proxy)
    {
        const string group = "org.gnome.system.proxy";
        foreach (var (kind, address) in ((string, string?)[])[("http", proxy.Http), ("https", proxy.Http), ("socks", proxy.Socks)])
        {
            await RunAsync("gsettings", "set", $"{group}.{kind}", "host", $"'{address?.Split(':')[0]}'");
            await RunAsync("gsettings", "set", $"{group}.{kind}", "port", address?.Split(':')[1] ?? "0");
        }

        await RunAsync("gsettings", "set", group, "autoconfig-url", $"'{proxy.AutoConfigUrl}'");
        await RunAsync("gsettings", "set", group, "mode", proxy.AutoConfigUrl is not null ? "'auto'" : proxy.Http is not null || proxy.Socks is not null ? "'manual'" : "'none'");
    }

    private static async Task SetKdeAsync(ProxyState proxy)
    {
        var type = proxy.AutoConfigUrl is not null ? "2" : proxy.Http is not null || proxy.Socks is not null ? "1" : "0";
        foreach (var (key, value) in ((string, string?)[])
            [("httpProxy", proxy.Http), ("httpsProxy", proxy.Http), ("socksProxy", proxy.Socks), ("Proxy Config Script", proxy.AutoConfigUrl), ("ProxyType", type)])
        {
            var text = key.EndsWith("Proxy", StringComparison.Ordinal) && value is not null ? $"{(key == "socksProxy" ? "socks" : "http")}://{value}" : value;
            await RunAsync($"kwriteconfig{KdeVersion}", "--file", "kioslaverc", "--group", "Proxy Settings", "--key", key, text ?? "");
        }
    }

    private static async Task SetMacAsync(ProxyState proxy)
    {
        foreach (var service in await MacServicesAsync())
        {
            foreach (var (kind, address) in ((string, string?)[])[("webproxy", proxy.Http), ("securewebproxy", proxy.Http), ("socksfirewallproxy", proxy.Socks)])
            {
                if (address is null) await RunAsync(MacTool, $"-set{kind}state", service, "off");
                else await RunAsync(MacTool, $"-set{kind}", service, address.Split(':')[0], address.Split(':')[1]);
            }

            if (proxy.AutoConfigUrl is null) await RunAsync(MacTool, "-setautoproxystate", service, "off");
            else await RunAsync(MacTool, "-setautoproxyurl", service, proxy.AutoConfigUrl);
        }
    }

    private static async Task<IEnumerable<string>> MacServicesAsync() =>
        (await RunAsync(MacTool, "-listallnetworkservices")).Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1).Where(line => line[0] != '*');

    /// <summary>Into the readable values, where 3.x and most other programs write.</summary>
    [SupportedOSPlatform("windows")]
    private static void SetRegistry(ProxyState proxy)
    {
        using var key = Registry.CurrentUser.CreateSubKey(WindowsKey);
        var server = proxy.Http is null ? proxy.Socks is null ? null : $"socks={proxy.Socks}"
            : proxy.Socks is null ? proxy.Http : $"http={proxy.Http};https={proxy.Http};socks={proxy.Socks}";
        SetOrDelete("ProxyServer", server);
        SetOrDelete("ProxyOverride", server is null ? null : "*.company.example;<local>");
        SetOrDelete("AutoConfigURL", proxy.AutoConfigUrl);
        key.SetValue("ProxyEnable", server is null ? 0 : 1, RegistryValueKind.DWord);
        new WinInet().Notify();

        void SetOrDelete(string name, string? value)
        {
            if (value is null) key.DeleteValue(name, throwOnMissingValue: false);
            else key.SetValue(name, value);
        }
    }

    [SupportedOSPlatform("windows")]
    private static string ReadRegistry()
    {
        var all = new StringBuilder();
        foreach (var path in (string[])[WindowsKey, WindowsKey + @"\Connections"])
        {
            using var key = Registry.CurrentUser.OpenSubKey(path);
            foreach (var name in key?.GetValueNames().Order(StringComparer.Ordinal) ?? Enumerable.Empty<string>())
            {
                var value = key!.GetValue(name);

                // The second number in these blocks counts the changes, so it is always another one.
                if (value is byte[] bytes) value = Convert.ToHexString([.. bytes[..4], .. bytes[8..]]);
                all.AppendJoin(' ', name, key.GetValueKind(name), value).AppendLine();
            }
        }

        return all.ToString();
    }

    private static async Task<string> RunAsync(string tool, params string[] arguments)
    {
        var answer = await Tools.RunAsync(tool, arguments, CancellationToken.None) ?? throw new IOException($"There is no {tool}.");
        return answer.ExitCode == 0 ? answer.Output : throw new IOException($"{tool} {string.Join(' ', arguments)}: {answer.Output}{answer.Errors}");
    }
}
