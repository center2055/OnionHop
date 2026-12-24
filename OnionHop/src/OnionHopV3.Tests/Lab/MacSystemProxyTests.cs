using System.Runtime.Versioning;
using OnionHopV3.Core.Platform.MacOS;
using Xunit;

namespace OnionHopV3.Tests.Lab;

/// <summary>The system proxy of macOS through the real networksetup, for every network service.</summary>
[Collection(LabComputer.OneAfterTheOther)]
[SupportedOSPlatform("macos")]
public sealed class MacSystemProxyTests : IDisposable
{
    private const int TorPort = 9050;
    private const int HttpPort = 9080;
    private const string Off = "off";
    private const string Foreign = "proxy.example.com:8080";

    private static readonly string[] Kinds = ["socksfirewallproxy", "webproxy", "securewebproxy"];

    private readonly string[] _services;
    private readonly Dictionary<(string Service, string Kind), string> _before = [];
    private readonly string? _path = Environment.GetEnvironmentVariable("PATH");

    public MacSystemProxyTests()
    {
        // The first line explains that an asterisk marks a service that is switched off.
        _services = NetworkSetup("-listallnetworkservices").Split('\n').Skip(1).Where(line => !line.StartsWith('*')).ToArray();
        Assert.True(_services.Length > 0, "The lab itself is broken: this Mac has no network service.");
        foreach (var service in _services)
        foreach (var kind in Kinds)
        {
            _before[(service, kind)] = Get(service, kind);
            Set(service, kind, Off);
        }
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("PATH", _path);
        foreach (var ((service, kind), value) in _before)
        {
            Set(service, kind, value);
        }
    }

    [LabTheory("macos")]
    [InlineData(Off)]
    [InlineData(Foreign)]
    public void A_session_that_ends_normally_puts_the_setting_from_before_back(string webProxy)
    {
        SetEverywhere("webproxy", webProxy);
        var session = new MacProxyService();

        session.ApplyTorProxy(TorPort, HttpPort, _ => { });
        Assert.True(session.IsApplied, "OnionHop set the proxy of macOS and says it did not.");
        AssertEverywhere($"127.0.0.1:{TorPort}", $"127.0.0.1:{HttpPort}", $"127.0.0.1:{HttpPort}", "The proxy of macOS is not OnionHop's Tor");

        session.RestorePreviousProxy(_ => { });
        AssertEverywhere(Off, webProxy, Off, "The setting from before the session was not put back");
    }

    [LabFact("macos")]
    public void A_whole_session_after_a_crash_leaves_no_proxy_behind()
    {
        // The crash, or a logout while connected: nothing was switched off.
        new MacProxyService().ApplyTorProxy(TorPort, HttpPort, _ => { });

        var session = new MacProxyService();
        session.ClearStaleTorProxy(_ => { });
        session.ApplyTorProxy(TorPort, HttpPort, _ => { });
        session.RestorePreviousProxy(_ => { });

        AssertEverywhere(Off, Off, Off,
            "After a crash and a normal session macOS still uses the proxy of the crashed session. Nobody listens there, so no website opens");
    }

    [LabFact("macos")]
    public void The_proxy_of_another_program_is_left_alone()
    {
        SetEverywhere("webproxy", Foreign);

        Assert.False(new MacProxyService().ClearStaleTorProxy(_ => { }), "OnionHop says it cleared a proxy that is not its own.");

        AssertEverywhere(Off, Foreign, Off, "A proxy that is not from OnionHop was changed");
    }

    [LabFact("macos")]
    public void Without_the_right_to_change_the_proxy_OnionHop_does_not_say_that_it_is_on()
    {
        // As in a standard account: networksetup shows everything and refuses every change.
        var folder = Directory.CreateTempSubdirectory("onionhop-lab-").FullName;
        var refusing = Path.Combine(folder, "networksetup");
        File.WriteAllText(refusing, """
            #!/bin/sh
            case "$1" in -set*) echo "** Error: Command requires admin privileges."; exit 14;; esac
            exec /usr/sbin/networksetup "$@"
            """);
        File.SetUnixFileMode(refusing, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Environment.SetEnvironmentVariable("PATH", $"{folder}:{_path}");
        var log = new List<string>();
        var session = new MacProxyService();

        session.ApplyTorProxy(TorPort, HttpPort, log.Add);

        Assert.False(session.IsApplied, "macOS refused to set the proxy, but OnionHop says it is on: " + string.Join(" ", log));
        Assert.True(log.Count > 0, "macOS refused to set the proxy, and OnionHop does not say so.");
    }

    private void AssertEverywhere(string socks, string web, string secureWeb, string whatFailed)
    {
        foreach (var service in _services)
        foreach (var (kind, expected) in Kinds.Zip([socks, web, secureWeb]))
        {
            Assert.True(Get(service, kind) == expected, $"{whatFailed}: {kind} of {service} is {Get(service, kind)} instead of {expected}.");
        }
    }

    private void SetEverywhere(string kind, string value)
    {
        foreach (var service in _services)
        {
            Set(service, kind, value);
        }

        Assert.True(Get(_services[0], kind) == value, "The lab itself is broken: networksetup does not let this account change the proxy.");
    }

    private static void Set(string service, string kind, string value)
    {
        if (value != Off)
        {
            var colon = value.LastIndexOf(':');
            NetworkSetup($"-set{kind}", service, value[..colon], value[(colon + 1)..]);
        }

        NetworkSetup($"-set{kind}state", service, value == Off ? "off" : "on");
    }

    /// <summary>"off", or the address and port that are in use.</summary>
    private static string Get(string service, string kind)
    {
        var lines = NetworkSetup($"-get{kind}", service).Split('\n');
        string Value(string label) => lines.FirstOrDefault(line => line.StartsWith(label))?[label.Length..].Trim() ?? string.Empty;
        return Value("Enabled:") == "Yes" ? $"{Value("Server:")}:{Value("Port:")}" : Off;
    }

    private static string NetworkSetup(params string[] args) => LabComputer.Run("/usr/sbin/networksetup", args).Output;
}
