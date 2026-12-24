using System.Text.RegularExpressions;
using OnionHopV3.Core.Platform.Linux;
using OnionHopV3.Core.Platform.MacOS;
using Xunit;

namespace OnionHopV3.Tests.Platform;

/// <summary>
/// The system proxy on Linux and macOS, against stand-ins for the desktop's tools: what an earlier session left behind
/// is not "restored", the user's own proxy is, and where nothing could be set the service does not claim it.
/// </summary>
public sealed class UnixProxyServiceTests
{
    private const string Gnome = "org.gnome.system.proxy";
    private readonly List<string> _log = [];

    [Theory]
    [InlineData("'manual'", "'127.0.0.1'", "9050", "'none'")] // Left by a session that crashed.
    [InlineData("'manual'", "'192.0.2.7'", "1080", "'manual'")]
    [InlineData("'manual'", "'127.0.0.1'", "9150", "'manual'")] // Another program's, on another port.
    [InlineData("'auto'", "'127.0.0.1'", "9050", "'auto'")]
    [InlineData("'none'", "''", "0", "'none'")]
    public void Gnome_gets_back_what_the_user_had_but_not_our_own_leftover(string mode, string host, string port, string expectedMode)
    {
        var desktop = new LinuxDesktop("gsettings") { [Gnome + " mode"] = mode, [Gnome + ".socks host"] = host, [Gnome + ".socks port"] = port };
        var proxy = new LinuxProxyService(desktop.Run, "ubuntu:GNOME");

        proxy.ApplyTorProxy(9050, 9080, _log.Add);
        Assert.True(proxy.IsApplied);
        Assert.Equal("'manual'", desktop[Gnome + " mode"]);
        Assert.Equal("9080", desktop[Gnome + ".https port"]);

        proxy.RestorePreviousProxy(_log.Add);
        Assert.False(proxy.IsApplied);
        Assert.Equal(expectedMode, desktop[Gnome + " mode"]);
        Assert.Equal(host, desktop[Gnome + ".socks host"]);
    }

    [Fact]
    public void With_socks_only_no_older_web_proxy_stays_in_the_way()
    {
        var desktop = new LinuxDesktop("gsettings") { [Gnome + " mode"] = "'none'", [Gnome + ".http host"] = "'192.0.2.7'" };
        var proxy = new LinuxProxyService(desktop.Run, "GNOME");

        proxy.ApplyTorProxy(9050, null, _log.Add);
        Assert.Equal("''", desktop[Gnome + ".http host"]);

        proxy.RestorePreviousProxy(_log.Add);
        Assert.Equal("'192.0.2.7'", desktop[Gnome + ".http host"]);
    }

    [Theory]
    [InlineData("sway", new string[0])]
    [InlineData(null, new[] { "gsettings-without-schemas", "gsettings" })]
    [InlineData("KDE", new string[0])]
    public void Where_nothing_could_be_set_it_says_so(string? name, string[] tools)
    {
        var proxy = new LinuxProxyService(new LinuxDesktop(tools).Run, name);

        proxy.ApplyTorProxy(9050, 9080, _log.Add);

        Assert.False(proxy.IsApplied);
        Assert.StartsWith("System proxy NOT set", Assert.Single(_log));
    }

    [Theory]
    [InlineData("5", "1", "http://192.0.2.7 8080", "socks://192.0.2.7 1080", "1")]
    [InlineData("6", "1", "", "socks://127.0.0.1:9050", "0")] // Left by a session that crashed.
    [InlineData("6", "", "", "", "0")]
    public void Kde_gets_its_own_setting_too_and_the_old_one_back(string version, string type, string http, string socks, string expectedType)
    {
        var desktop = new LinuxDesktop("gsettings", "kwriteconfig" + version, "kreadconfig" + version)
        {
            ["Proxy Settings/ProxyType"] = type, ["Proxy Settings/httpProxy"] = http, ["Proxy Settings/socksProxy"] = socks
        };
        var proxy = new LinuxProxyService(desktop.Run, "KDE");

        proxy.ApplyTorProxy(9050, 9080, _log.Add);
        Assert.Equal("'manual'", desktop[Gnome + " mode"]);
        Assert.Equal("1", desktop["Proxy Settings/ProxyType"]);
        Assert.Equal("socks://127.0.0.1:9050", desktop["Proxy Settings/socksProxy"]);
        Assert.Equal("http://127.0.0.1:9080", desktop["Proxy Settings/httpsProxy"]);

        proxy.RestorePreviousProxy(_log.Add);
        Assert.Equal(expectedType, desktop["Proxy Settings/ProxyType"]);
        Assert.Equal(http, desktop["Proxy Settings/httpProxy"]);
        Assert.Equal(socks, desktop["Proxy Settings/socksProxy"]);
    }

    [Fact]
    public void Kde_without_its_tools_is_named_in_the_log()
    {
        var proxy = new LinuxProxyService(new LinuxDesktop("gsettings").Run, "KDE");

        proxy.ApplyTorProxy(9050, 9080, _log.Add);

        Assert.True(proxy.IsApplied);
        Assert.Contains(_log, line => line.StartsWith("KDE's own proxy setting could not be changed"));
    }

    [Theory]
    [InlineData("127.0.0.1", 9050, false)] // Left by a session that crashed.
    [InlineData("127.0.0.1", 9150, true)]
    [InlineData("192.0.2.7", 1080, true)]
    public void Macos_gets_back_what_the_user_had_but_not_our_own_leftover(string server, int port, bool expected)
    {
        var mac = new Mac { ["socksfirewall"] = (true, server, port), ["web"] = (true, server, 9080) };
        var proxy = new MacProxyService(mac.Run);

        proxy.ApplyTorProxy(9050, 9080, _log.Add);
        Assert.True(proxy.IsApplied);
        Assert.Equal((true, "127.0.0.1", 9050), mac["socksfirewall"]);

        proxy.RestorePreviousProxy(_log.Add);
        Assert.Equal(expected, mac["socksfirewall"].On);
        Assert.Equal(expected, mac["web"].On);
        if (expected) Assert.Equal((true, server, port), mac["socksfirewall"]);
    }

    [Fact]
    public void Macos_without_the_right_to_change_the_proxy_says_so()
    {
        var proxy = new MacProxyService(new Mac { MayChange = false }.Run);

        proxy.ApplyTorProxy(9050, 9080, _log.Add);

        Assert.False(proxy.IsApplied);
        Assert.StartsWith("System proxy NOT set", Assert.Single(_log));
    }

    /// <summary>gsettings and KDE's config tools, with what they store. Reads the arguments as .NET does on Linux.</summary>
    private sealed class LinuxDesktop(params string[] tools) : Dictionary<string, string>
    {
        public string? Run(string tool, string arguments)
        {
            var words = Regex.Matches(arguments, "\"([^\"]*)\"|(\\S+)").Select(word => word.Groups[1].Value + word.Groups[2].Value).ToArray();
            if (tool == "which") return tools.Contains(arguments) ? "/usr/bin/" + arguments : string.Empty;
            if (!tools.Contains(tool)) return null;
            if (tools.Contains("gsettings-without-schemas")) return string.Empty;

            switch (tool[..^1], words)
            {
                case (_, ["get", var schema, var key]):
                    return this.GetValueOrDefault($"{schema} {key}", string.Empty);
                case (_, ["set", var schema, var key, var value]):
                    this[$"{schema} {key}"] = value;
                    break;
                case ("kreadconfig", ["--file", "kioslaverc", "--group", var group, "--key", var key]):
                    return this.GetValueOrDefault($"{group}/{key}", string.Empty);
                case ("kwriteconfig", ["--file", "kioslaverc", "--group", var group, "--key", var key, var value]):
                    this[$"{group}/{key}"] = value;
                    break;
            }

            return string.Empty;
        }
    }

    /// <summary>networksetup with one network service.</summary>
    private sealed class Mac : Dictionary<string, (bool On, string Server, int Port)>
    {
        public bool MayChange { get; init; } = true;

        public (bool, string) Run(string arguments)
        {
            if (arguments == "-listallnetworkservices") return (true, "An asterisk (*) denotes that a network service is disabled.\nWi-Fi");
            var match = Regex.Match(arguments, "^-(get|set)(\\w+)proxy(state)? \"Wi-Fi\"(?: (\\S+))?(?: (\\d+))?$");
            var kind = match.Groups[2].Value;
            var now = this.GetValueOrDefault(kind, (On: false, Server: "", Port: 0));
            if (match.Groups[1].Value == "get")
            {
                return (true, $"Enabled: {(now.On ? "Yes" : "No")}\nServer: {now.Server}\nPort: {now.Port}\nAuthenticated Proxy Enabled: 0");
            }

            if (!MayChange) return (false, "** Error: Command requires admin privileges.");
            this[kind] = match.Groups[3].Success
                ? (match.Groups[4].Value == "on", now.Server, now.Port)
                : (true, match.Groups[4].Value, int.Parse(match.Groups[5].Value));
            return (true, string.Empty);
        }
    }
}
