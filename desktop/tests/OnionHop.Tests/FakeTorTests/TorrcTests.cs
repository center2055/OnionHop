using System.Net;
using System.Net.Sockets;
using FakeTor;
using FakeTor.Scripts;

namespace OnionHop.Tests.FakeTorTests;

/// <summary>FakeTor takes every torrc that Tor takes, and refuses the others with the same words.</summary>
public sealed class TorrcTests : IAsyncDisposable
{
    private const string Print = "0123456789ABCDEF0123456789ABCDEF01234567";
    private const string Obfs4 = $"Bridge obfs4 192.0.2.1:443 {Print} cert=abc iat-mode=0";

    private readonly FakeTorLab _lab = new();

    /// <summary>Both are what the Android app writes and Tor 0.4.9.18 takes, only with other folders.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("""
        UseBridges 1
        ClientTransportPlugin obfs4,webtunnel,snowflake,meek_lite exec {folder}/libLyrebird.so
        Bridge obfs4 192.0.2.1:443 0123456789ABCDEF0123456789ABCDEF01234567 cert=abc iat-mode=0
        Bridge 192.0.2.7:9001 0123456789ABCDEF0123456789ABCDEF01234567
        Bridge [2001:db8::1]:443 0123456789ABCDEF0123456789ABCDEF01234567
        ExitNodes {se}
        """)]
    public async Task Takes_a_real_torrc(string more)
    {
        string torrc = ("""
            DataDirectory {folder}/data
            GeoIPFile {folder}/geoip
            Log notice stdout
            SocksPort 127.0.0.1:{port} PreferSOCKSNoAuth
            ControlPort {control}
            CookieAuthentication 1
            CookieAuthFile {folder}/cookie
            __OwningControllerProcess {pid}
            ClientOnly 1
            AvoidDiskWrites 1
            DormantCanceledByStartup 1
            ConnectionPadding auto

            """ + more)
            .Replace("{folder}", _lab.Folder.Replace('\\', '/'), StringComparison.Ordinal)
            .Replace("{control}", OperatingSystem.IsWindows() ? "127.0.0.1:auto" : $"unix:{_lab.Folder}/control", StringComparison.Ordinal)
            .Replace("{pid}", $"{Environment.ProcessId}", StringComparison.Ordinal)
            .Replace("{port}", $"{FakeTorLab.FreePort()}", StringComparison.Ordinal);
        var tor = _lab.Start(torrc, ReadyScripts.GoodDirectStart);
        using var control = await RawControl.ConnectAsync(tor.ControlPort);
        string cookie = Convert.ToHexString(await File.ReadAllBytesAsync(Path.Combine(_lab.Folder, "cookie"), TestContext.Current.CancellationToken));
        Assert.Equal("250 OK\r\n", await control.AskAsync("AUTHENTICATE " + cookie));
        Assert.DoesNotContain(tor.LogLines, line => line.Contains("[warn]", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("SocksPrt 9050", "Failed to parse/validate config: Unknown option 'SocksPrt'.  Failing.")]
    [InlineData("UseBridges yes", "Failed to parse/validate config: Could not parse UseBridges: Unrecognized value yes. Allowed values are 0 and 1.")]
    [InlineData("ConnectionPadding 2", "Failed to parse/validate config: Could not parse ConnectionPadding: Unrecognized value 2. Allowed values are 0, 1, and auto.")]
    [InlineData("NumEntryGuards -1", "Failed to parse/validate config: Could not parse NumEntryGuards: Integer -1 is malformed or out of bounds. Allowed values are between 0 and 2147483647.")]
    [InlineData("MaxCircuitDirtiness 10 lunches", "Failed to parse/validate config: Could not parse MaxCircuitDirtiness: Provided value is malformed or out of bounds: Unknown unit in 10 lunches")]
    [InlineData("ExitNodes {se},{swe}", "Entry '{swe}' in ExitNodes is malformed. Discarding entire list.", "Failed to parse/validate config: Invalid router list.")]
    [InlineData("UseBridges 1", "Failed to parse/validate config: If you set UseBridges, you must specify at least one bridge.")]
    [InlineData("UseBridges 1\nEntryNodes {se}\n" + Obfs4, "Failed to parse/validate config: You cannot set both UseBridges and EntryNodes.")]
    [InlineData("Bridge obfs4", "Too few items to Bridge line.", "Failed to parse/validate config: Bridge line did not parse. See logs for details.")]
    [InlineData("Bridge obfs4 example.org:443", "Error parsing Bridge address 'example.org:443'", "Failed to parse/validate config: Bridge line did not parse. See logs for details.")]
    [InlineData("Bridge obfs4 192.0.2:443 cert=abc", "Error parsing Bridge address '192.0.2:443'", "Failed to parse/validate config: Bridge line did not parse. See logs for details.")]
    [InlineData("Bridge obfs4 192.0.2.1:443 cert", "Key digest for Bridge is wrong length.", "Failed to parse/validate config: Bridge line did not parse. See logs for details.")]
    [InlineData("Bridge obfs4 192.0.2.1:443 cert=abc iat", "'iat' is not a k=v item.", "Failed to parse/validate config: Bridge line did not parse. See logs for details.")]
    [InlineData("Bridge 192.0.2.1:443 cert=abc", "Key digest for Bridge is wrong length.", "Failed to parse/validate config: Bridge line did not parse. See logs for details.")]
    [InlineData("ClientTransportPlugin obfs4 exec", "Too few arguments on ClientTransportPlugin line.", "Failed to parse/validate config: Invalid client transport line. See logs for details.")]
    [InlineData("ClientTransportPlugin meek-lite exec x", "Transport name is not a C identifier (meek-lite).", "Failed to parse/validate config: Invalid client transport line. See logs for details.")]
    [InlineData("ClientTransportPlugin obfs4 run x", "Strange ClientTransportPlugin type 'run'", "Failed to parse/validate config: Invalid client transport line. See logs for details.")]
    [InlineData("SocksPort 127.0.0.1", "SocksPort line has address but no port", "Failed to parse/validate config: Invalid SocksPort configuration")]
    [InlineData("SocksPort 127.0.0.1:99999", "Couldn't parse address \"127.0.0.1:99999\" for SocksPort", "Failed to parse/validate config: Invalid SocksPort configuration")]
    [InlineData("SocksPort 0", "You specified a nonzero SocksPort along with 'SocksPort 0' in the same configuration. Did you mean to disable SocksPort or not?", "Failed to parse/validate config: Invalid SocksPort configuration")]
    [InlineData("Socks5Proxy 192.0.2.1:1080\nHTTPSProxy 192.0.2.1:8080", "Failed to parse/validate config: You have configured more than one proxy type. (Socks4Proxy|Socks5Proxy|HTTPSProxy|TCPProxy)")]
    [InlineData("Socks5ProxyUsername me", "Failed to parse/validate config: Socks5ProxyPassword must be included with Socks5ProxyUsername.")]
    [InlineData("HashedControlPassword secret", "Failed to parse/validate config: Bad HashedControlPassword: wrong length or bad encoding")]
    [InlineData("__OwningControllerProcess me", "Failed to parse/validate config: Bad OwningControllerProcess: invalid PID")]
    [InlineData("Log loud stdout", "Couldn't parse log levels in Log option 'Log loud stdout'", "Failed to parse/validate config: Failed to validate Log options. See logs for details.")]
    [InlineData("DataDirectory \"C:\\q\"", "Error while parsing configuration: Invalid escape sequence in quoted string")]
    [InlineData("DataDirectory \"a\" b", "Error while parsing configuration: Excess data after quoted string")]
    public async Task Refuses_a_wrong_line_with_the_words_of_tor(string line, params string[] warnings)
    {
        var tor = _lab.Start(new TorScript(), line);
        Assert.Equal(1, await FakeTorLab.ExitCodeAsync(tor));
        Assert.Equal([.. warnings.Select(text => $"[warn] {text}"), "[err] Reading config failed--see warnings above."], WithoutTime(tor).TakeLast(warnings.Length + 1));
    }

    /// <summary>One bridge with too long settings costs the whole start (#93). A semicolon counts twice, because Tor puts a backslash in front of it.</summary>
    [Theory]
    [InlineData(505, "", true)]
    [InlineData(506, "", false)]
    [InlineData(503, ";", true)]
    [InlineData(504, ";", false)]
    public async Task Takes_510_bytes_of_settings_for_a_bridge(int letters, string end, bool isGood)
    {
        var tor = _lab.Start(new TorScript(), $"Bridge obfs4 192.0.2.1:443 {Print} cert={new string('a', letters)}{end}");
        if (isGood)
        {
            using var control = await FakeTorLab.LoggedInAsync(tor);
            return;
        }
        Assert.Equal(1, await FakeTorLab.ExitCodeAsync(tor));
        Assert.Contains("[warn] SOCKS arguments can't be more than 510 bytes (511).", WithoutTime(tor));
    }

    /// <summary>Tor for Windows is built without them.</summary>
    [Fact]
    public async Task Knows_local_sockets_except_on_windows()
    {
        string path = Path.Combine(_lab.Folder, "two words");
        var tor = _lab.Start($"DataDirectory {_lab.DataDirectory}\nSocksPort auto\nControlPort unix:\"{path}\" GroupWritable\n", new TorScript());
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(1, await FakeTorLab.ExitCodeAsync(tor));
            Assert.Contains("[warn] Unix sockets not supported on this system.", WithoutTime(tor));
            return;
        }
        Assert.Equal(path, tor.ControlPort.ToString());
        using var control = await FakeTorLab.LoggedInAsync(tor);
        Assert.Equal($"\"unix:{path}\"", await control.InfoAsync("net/listeners/control"));
        Assert.DoesNotContain(tor.LogLines, line => line.Contains("[warn]", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("0 IsolateDestAddr")]
    public async Task Zero_switches_the_socks_port_off(string line)
    {
        var tor = _lab.Start($"DataDirectory {_lab.DataDirectory}\nControlPort auto\nSocksPort {line}\n", ReadyScripts.GoodDirectStart);
        using var control = await FakeTorLab.ReadyAsync(tor);
        Assert.Equal("", await control.InfoAsync("net/listeners/socks"));
    }

    [Theory]
    [InlineData("MaxCircuitDirtiness 60\nMaxCircuitDirtiness 90", "Option 'MaxCircuitDirtiness' used more than once; all but the last value will be ignored.")]
    [InlineData("OptimisticData 1", "Skipping obsolete configuration option \"OptimisticData\".")]
    [InlineData("AvoidDisk 1", "The abbreviation 'AvoidDisk' is deprecated. Please use 'AvoidDiskWrites' instead")]
    [InlineData("SocksPort auto Quickly", "Unrecognized SocksPort option '\"Quickly\"'")]
    [InlineData("SocksPort auto IsolateDestAddr", "FakeTor does not act on IsolateDestAddr.")]
    [InlineData("Bridge", "Linelist option 'Bridge' has no value. Skipping.")]
    public async Task Only_warns_about_smaller_mistakes(string line, string warning)
    {
        var tor = _lab.Start(new TorScript(), line);
        Assert.Contains("[warn] " + warning, WithoutTime(tor));
        using var control = await FakeTorLab.LoggedInAsync(tor);
    }

    [Fact]
    public async Task Reads_comments_quotes_and_long_lines_as_tor_does()
    {
        var tor = _lab.Start(new TorScript(), """
            # a comment
            maxcircuitdirtiness   20 minutes   # and another one
            Socks5ProxyUsername "\"b\" \\ \x41\102 \303\244"
            Socks5ProxyPassword one\
            two
            """);
        using var control = await FakeTorLab.LoggedInAsync(tor);
        Assert.Equal("250 MaxCircuitDirtiness=20 minutes\r\n", await control.AskAsync("GETCONF maxcircuitdirtiness"));
        // Tor uses quotes only where it has to, and writes every byte outside of ASCII as a number.
        Assert.Equal("250 Socks5ProxyUsername=\"\\\"b\\\" \\\\ AB \\303\\244\"\r\n", await control.AskAsync("GETCONF Socks5ProxyUsername"));
        Assert.Equal("250 Socks5ProxyPassword=onetwo\r\n", await control.AskAsync("GETCONF Socks5ProxyPassword"));
    }

    /// <summary>Recorded from Tor 0.4.9.18.</summary>
    [Fact]
    public async Task A_port_that_is_in_use_ends_the_start()
    {
        using var other = new TcpListener(IPAddress.Loopback, 0);
        other.Start();
        var tor = _lab.Start($"DataDirectory {_lab.DataDirectory}\nSocksPort {other.LocalEndpoint}\n", ReadyScripts.GoodDirectStart);
        Assert.Equal(1, await FakeTorLab.ExitCodeAsync(tor));
        string words = OperatingSystem.IsWindows() ? "Address already in use [WSAEADDRINUSE ]" : "Address already in use";
        Assert.Equal(
            [
                $"[notice] Opening Socks listener on {other.LocalEndpoint}",
                $"[warn] Could not bind to {other.LocalEndpoint}: {words}. Is Tor already running?",
                "[warn] Failed to parse/validate config: Failed to bind one of the listener ports.",
                "[err] Reading config failed--see warnings above.",
            ],
            WithoutTime(tor).TakeLast(4));
    }

    [Fact]
    public async Task Never_opens_a_port_to_the_network()
    {
        var tor = _lab.Start($"DataDirectory {_lab.DataDirectory}\nSocksPort 0.0.0.0:{FakeTorLab.FreePort()}\n", ReadyScripts.GoodDirectStart);
        Assert.Equal(IPAddress.Loopback, tor.SocksPort.Address);
        using var app = await FakeTorLab.AppAsync(tor);
        await app.GreetAsync();
    }

    /// <summary>Sharing with the home network is a second line with the same port and another address (#85, #89).</summary>
    [Fact]
    public async Task A_port_for_the_home_network_gets_a_place_of_its_own()
    {
        int port = FakeTorLab.FreePort();
        var tor = _lab.Start(
            $"DataDirectory {_lab.DataDirectory}\nSocksPort 127.0.0.1:{port}\nSocksPort 192.0.2.5:{port}\nControlPort auto\n",
            ReadyScripts.GoodDirectStart);
        Assert.Equal(port, tor.SocksPort.Port);
        using var control = await FakeTorLab.ReadyAsync(tor);
        string[] open = (await control.InfoAsync("net/listeners/socks")).Split(' ');
        Assert.Equal(2, open.Length);
        var shared = IPEndPoint.Parse(open[1].Trim('"'));
        Assert.Equal(IPAddress.Loopback, shared.Address);
        using var app = await RawSocks.ConnectAsync(shared);
        await app.GreetAsync();

        // A change of something else must leave both alone.
        await control.AskAsync("SETCONF MaxCircuitDirtiness=60");
        Assert.Equal(open, (await control.InfoAsync("net/listeners/socks")).Split(' '));
    }

    [Fact]
    public async Task A_folder_is_only_made_inside_of_one_that_exists()
    {
        var tor = _lab.Start($"DataDirectory {_lab.Folder}/a/b\n", new TorScript());
        Assert.Equal(1, await FakeTorLab.ExitCodeAsync(tor));
        Assert.Contains($"[warn] Failed to parse/validate config: Couldn't create private data directory \"{_lab.Folder}/a/b\"", WithoutTime(tor));
    }

    [Fact]
    public async Task Never_uses_the_folder_of_a_real_tor()
    {
        var tor = _lab.Start("SocksPort auto\n", new TorScript());
        Assert.Equal(1, await FakeTorLab.ExitCodeAsync(tor));
        Assert.Contains("[warn] Failed to parse/validate config: FakeTor needs a DataDirectory.", WithoutTime(tor));
    }

    [Fact]
    public async Task Two_never_share_one_data_directory()
    {
        var clock = new FastClock();
        var first = _lab.Start(new TorScript());
        using (await FakeTorLab.LoggedInAsync(first))
        {
            var second = _lab.Start(_lab.Torrc(), new TorScript(), clock);
            Assert.Equal(1, await clock.RunUntilAsync(second.Exited));
            Assert.Equal(
                [
                    "[warn] It looks like another Tor process is running with the same data directory.  Waiting 5 seconds to see if it goes away.",
                    "[err] No, it's still there.  Exiting.",
                ],
                WithoutTime(second).TakeLast(2));
        }
        await first.DisposeAsync();
        using var control = await FakeTorLab.LoggedInAsync(_lab.Start(new TorScript()));
    }

    [Fact]
    public async Task Log_lines_go_only_where_the_torrc_says()
    {
        var quiet = _lab.Start(ReadyScripts.GoodDirectStart, "Log notice file x.txt");
        using var control = await FakeTorLab.LoggedInAsync(quiet);
        Assert.DoesNotContain(quiet.LogLines, line => line.Contains("Bootstrapped", StringComparison.Ordinal));
    }

    public ValueTask DisposeAsync() => _lab.DisposeAsync();

    private static IEnumerable<string> WithoutTime(FakeTorProcess tor) => tor.LogLines.Select(line => line[line.IndexOf('[', StringComparison.Ordinal)..]);
}
