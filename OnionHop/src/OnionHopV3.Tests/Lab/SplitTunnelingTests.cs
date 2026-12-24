using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using OnionHopV3.Core.Platform;
using OnionHopV3.Core.Services;
using Xunit;

namespace OnionHopV3.Tests.Lab;

/// <summary>
/// Split tunneling with the real sing-box and real programs. Instead of a tunnel, the programs use a proxy
/// port of sing-box, and Tor and the direct way are two small servers that answer with their name. The
/// rules are the ones OnionHop writes.
/// </summary>
[Collection(LabComputer.OneAfterTheOther)]
public sealed class SplitTunnelingTests : IDisposable
{
    private const string Epic = "Epic Games Launcher.exe";
    private const string Launcher = "launcher.exe";
    private const string Docker = "Docker.exe";

    private readonly string _folder = Directory.CreateTempSubdirectory("onionhop-lab-").FullName;
    private readonly Way _tor = new("tor");
    private readonly Way _direct = new("direct");
    private readonly StringBuilder _coreLog = new();
    private readonly int _corePort = LabComputer.FreePort();
    private Process? _core;

    private static string SingBox => Path.Combine(LabComputer.RepoRoot, "OnionHop", "vpn", PlatformHelper.SingBoxBinaryName);

    public void Dispose()
    {
        _core?.Kill();
        _core?.WaitForExit();
        _core?.Dispose();
        _tor.Dispose();
        _direct.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    [LabTheory("windows", "linux")]
    // Torified app, bypassed app, all web traffic through Tor, and the way each of the three programs takes.
    [InlineData(Epic, "", false, "tor", "direct", "direct")]
    [InlineData("LAUNCHER.exe", "", false, "direct", "tor", "direct")]
    [InlineData("", "docker.EXE", true, "tor", "tor", "direct")]
    [InlineData(Launcher, Epic, true, "direct", "tor", "tor")]
    public void Only_the_chosen_program_takes_the_chosen_way(string torApp, string bypassedApp, bool allWebThroughTor, string epic, string launcher, string docker)
    {
        StartCore(Names(torApp), Names(bypassedApp), allWebThroughTor);

        AssertWay(Epic, epic);
        AssertWay(Launcher, launcher);
        AssertWay(Docker, docker);
    }

    // The bypass list is read as names with and without spaces. "Docker" is a word of a name here, not a choice.
    [LabFact("windows")]
    public void Bypassing_Docker_Desktop_does_not_send_Docker_around_Tor()
    {
        var bypassed = TorLogHelper.ParseProcessNames("Docker Desktop.exe\nEpic Games Launcher.exe", isWindows: true, torApps: ["firefox.exe"]);

        StartCore([], bypassed, allWebThroughTor: true);

        AssertWay(Epic, "direct");
        AssertWay(Docker, "tor");
        AssertWay(Launcher, "tor");
    }

    [LabFact("windows", "linux")]
    public void The_core_accepts_the_configuration_of_every_mode()
    {
        bool[] either = [false, true];
        var refused =
            from hybrid in either
            from secureDns in either
            from dohServer in new[] { "dns.example.com", "192.0.2.53" }
            from allWeb in either
            from everything in either
            let mode = $"{(hybrid ? "split tunneling" : "everything through Tor")}, secure DNS {(secureDns ? "on, " + dohServer : "off")}, " +
                       $"all web traffic through Tor {(allWeb ? "on" : "off")}, {(everything ? "with" : "without")} own lists"
            let config = VpnConfigBuilder.BuildJson(
                hybrid, secureDns, socksPort: 9050,
                torAppProcessNames: everything ? Names(Epic) : [],
                bypassAppProcessNames: everything ? Names(Docker) : [],
                routeAllWebTrafficThroughTor: allWeb, blockQuicForTorApps: everything, blockUdpTraffic: true,
                dohServer, dohServerPort: 443, dohPath: null,
                tunStack: everything ? "gvisor" : "mixed", tunMtu: everything ? 1400 : null, tunStrictRoute: true, tunIncludeIpv6: everything,
                interfaceName: null,
                bypassRoutingEntries: everything ? ["example.com", "198.51.100.0/24"] : null,
                blockRoutingEntries: everything ? ["ads.example.com", "203.0.113.9"] : null,
                bypassCountries: everything ? ["ir"] : null, blockCountries: everything ? ["cn"] : null,
                bypassSiteCategories: everything ? ["category-ir"] : null, blockSiteCategories: everything ? ["category-ads-all"] : null,
                networkDnsServer: everything ? "192.0.2.1" : null)
            let check = LabComputer.Run(SingBox, "check", "--disable-color", "-c", Write(config))
            where check.ExitCode != 0
            select $"{mode}: {check.Errors}";

        var list = refused.ToList();
        Assert.True(list.Count == 0, $"sing-box refuses the configuration of {list.Count} mode(s), so they cannot connect:\n{string.Join("\n", list)}");
    }

    private static string[] Names(string name) => name.Length == 0 ? [] : [NameHere(name)];

    // Programs have no ".exe" outside Windows.
    private static string NameHere(string name) => OperatingSystem.IsWindows() ? name : name[..^4];

    private void AssertWay(string program, string expected)
    {
        var copy = Path.Combine(_folder, NameHere(program));
        if (!File.Exists(copy))
        {
            File.Copy(OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "curl.exe") : "/usr/bin/curl", copy);
        }

        var answer = LabComputer.Run(copy, "-q", "--silent", "--show-error", "--max-time", "20", "--proxy", $"socks5h://127.0.0.1:{_corePort}", "http://www.example.com/");
        Assert.True(answer.Output == expected,
            $"{NameHere(program)} should take the way '{expected}' and took '{answer.Output}'. {answer.Errors}\nWhat sing-box saw:\n{CoreLog("process path", "match")}");
    }

    private void StartCore(IReadOnlyList<string> torApps, IReadOnlyList<string> bypassedApps, bool allWebThroughTor)
    {
        var config = JsonNode.Parse(VpnConfigBuilder.BuildJson(
            hybridRouting: true, secureDns: true, socksPort: _tor.Port,
            torApps, bypassedApps, allWebThroughTor, blockQuicForTorApps: true, blockUdpTraffic: true,
            dohServer: null, dohServerPort: 443, dohPath: null, tunStack: null, tunMtu: null, tunStrictRoute: true))!;
        config["inbounds"] = new JsonArray(new JsonObject
        {
            ["type"] = "mixed", ["tag"] = "programs", ["listen"] = "127.0.0.1", ["listen_port"] = _corePort
        });
        var direct = config["outbounds"]!.AsArray().Single(outbound => (string?)outbound!["tag"] == "direct")!;
        direct["type"] = "socks";
        direct["server"] = "127.0.0.1";
        direct["server_port"] = _direct.Port;

        _core = Process.Start(new ProcessStartInfo(SingBox, ["run", "--disable-color", "-D", _folder, "-c", Write(config.ToJsonString())])
        {
            RedirectStandardError = true
        })!;
        _core.ErrorDataReceived += (_, line) =>
        {
            lock (_coreLog)
            {
                _coreLog.AppendLine(line.Data);
            }
        };
        _core.BeginErrorReadLine();
        Assert.True(LabComputer.WaitFor(() => _core.HasExited || CoreLog("sing-box started").Length > 0, 60) && !_core.HasExited,
            "sing-box does not start with the rules OnionHop writes:\n" + CoreLog("FATAL", "ERROR"));
    }

    private string CoreLog(params string[] having)
    {
        lock (_coreLog)
        {
            return string.Join("\n", _coreLog.ToString().Split('\n').Where(line => having.Any(line.Contains)));
        }
    }

    private string Write(string config)
    {
        var path = Path.Combine(_folder, "config.json");
        File.WriteAllText(path, config);
        return path;
    }

    /// <summary>A SOCKS server that lets nothing out and answers every web request with its own name.</summary>
    private sealed class Way : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly string _name;

        public Way(string name)
        {
            _name = name;
            _listener.Start();
            _ = AcceptAsync();
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        private async Task AcceptAsync()
        {
            while (true)
            {
                try
                {
                    _ = AnswerAsync(await _listener.AcceptTcpClientAsync());
                }
                catch (Exception ex) when (ex is ObjectDisposedException or SocketException or InvalidOperationException)
                {
                    return;
                }
            }
        }

        private async Task AnswerAsync(TcpClient client)
        {
            using (client)
            {
                var stream = client.GetStream();
                var request = new byte[4096];
                byte[][] answers =
                [
                    [5, 0], // No password.
                    [5, 0, 0, 1, 0, 0, 0, 0, 0, 0], // Connected.
                    Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {_name.Length}\r\nConnection: close\r\n\r\n{_name}")
                ];
                foreach (var answer in answers)
                {
                    if (await stream.ReadAsync(request) > 0)
                    {
                        await stream.WriteAsync(answer);
                    }
                }
            }
        }

        public void Dispose() => _listener.Dispose();
    }
}
