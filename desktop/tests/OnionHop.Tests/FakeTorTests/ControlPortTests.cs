using System.Net;
using System.Net.Sockets;
using FakeTor.Scripts;

namespace OnionHop.Tests.FakeTorTests;

/// <summary>What the control port answers after the login.</summary>
public sealed class ControlPortTests : IAsyncDisposable
{
    private const string SecondExit = "C2C2C2C2C2C2C2C2C2C2C2C2C2C2C2C2C2C2C2C2";

    private readonly FakeTorLab _lab = new();
    private readonly FastClock _clock = new();

    /// <summary>The two bad lines are recorded from Tor 0.4.9.18.</summary>
    [Theory]
    [InlineData("GETINFO version", "250-version=0.4.9.18\r\n250 OK\r\n")]
    [InlineData("getinfo traffic/read traffic/written", "250-traffic/read=0\r\n250-traffic/written=0\r\n250 OK\r\n")]
    [InlineData("GETINFO status/circuit-established", "250-status/circuit-established=0\r\n250 OK\r\n")]
    [InlineData("GETINFO network-liveness", "250-network-liveness=down\r\n250 OK\r\n")]
    [InlineData("GETINFO circuit-status", "250-circuit-status=\r\n250 OK\r\n")]
    [InlineData("GETINFO nonsense", "552 Unrecognized key \"nonsense\"\r\n")]
    [InlineData("GETINFO nonsense version more", "552-Unrecognized key \"nonsense\"\r\n552 Unrecognized key \"more\"\r\n")]
    [InlineData("GETINFO consensus/valid-until", "551 No consensus available\r\n")]
    [InlineData("GETINFO ip-to-country/192.0.2.1", "551 GeoIP data not loaded\r\n")]
    [InlineData("SETEVENTS BW CIRC", "250 OK\r\n")]
    [InlineData("SETEVENTS BW CIRCUS", "552 Unrecognized event \"CIRCUS\"\r\n")]
    [InlineData("SETCONF ExitNodes={swe}", "513 Unacceptable option value: Invalid router list.\r\n")]
    [InlineData("SETCONF Nonsense=1", "552 Unrecognized option: Unknown option 'Nonsense'.  Failing.\r\n")]
    [InlineData("SETCONF ExitNodes=\"{se}", "512 Bad arguments to SETCONF: Cannot parse keyword argument(s)\r\n")]
    [InlineData("SETCONF DataDirectory=elsewhere", "553 Transition not allowed: While Tor is running, changing DataDirectory is not allowed\r\n")]
    [InlineData("GETCONF ExitNodes ClientOnly", "250-ExitNodes\r\n250 ClientOnly\r\n")]
    [InlineData("GETCONF Nonsense", "552 Unrecognized configuration key \"Nonsense\"\r\n")]
    [InlineData("SIGNAL DANCE", "552 Unrecognized signal code \"DANCE\"\r\n")]
    [InlineData("CLOSECIRCUIT 7", "552 Unknown circuit \"7\"\r\n")]
    [InlineData("CLOSECIRCUIT", "512 Bad arguments to CLOSECIRCUIT: Need at least 1 argument(s)\r\n")]
    [InlineData("SING", "510 Unrecognized command \"SING\"\r\n")]
    [InlineData("+SING\r\nla\r\n.", "510 Unrecognized command \"+SING\"\r\n")]
    public async Task Answers_word_for_word(string command, string reply)
    {
        using var control = await FakeTorLab.LoggedInAsync(_lab.Start(new TorScript()));
        Assert.Equal(reply, await control.AskAsync(command));
        Assert.Equal("250 OK\r\n", await control.AskAsync("SETEVENTS"));
    }

    [Fact]
    public async Task Says_goodbye()
    {
        using var control = await FakeTorLab.LoggedInAsync(_lab.Start(new TorScript()));
        Assert.Equal("250 closing connection\r\n", await control.AskAsync("QUIT"));
        Assert.Null(await control.ReadMessageAsync());
    }

    [Fact]
    public async Task Describes_the_first_circuit_and_its_relays()
    {
        var tor = _lab.Start(_lab.Torrc(_lab.GeoIpLine()), ReadyScripts.GoodDirectStart, _clock);
        using var control = await FakeTorLab.ReadyAsync(tor);
        const string Path = "$A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1~guardone,"
            + "$A2A2A2A2A2A2A2A2A2A2A2A2A2A2A2A2A2A2A2A2~guardtwo,$C1C1C1C1C1C1C1C1C1C1C1C1C1C1C1C1C1C1C1C1~exitone";
        Assert.Equal(
            $"1 BUILT {Path} BUILD_FLAGS=NEED_CAPACITY PURPOSE=GENERAL TIME_CREATED=2026-12-24T18:00:00.000000",
            await control.InfoAsync("circuit-status"));
        Assert.Equal("$A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1~guardone CONNECTED", await control.InfoAsync("orconn-status"));
        Assert.Equal("2026-12-24 20:00:00", await control.InfoAsync("consensus/valid-until"));
        Assert.Equal("de", await control.InfoAsync("ip-to-country/203.0.113.2"));
        Assert.Equal("??", await control.InfoAsync("ip-to-country/203.0.113.99"));
        Assert.Equal("551 GeoIP data not loaded\r\n", await control.AskAsync("GETINFO ip-to-country/2001:db8::2"));
        Assert.Equal("551 Invalid address family\r\n", await control.AskAsync("GETINFO ip-to-country/example.org"));
        Assert.Equal(
            $"250+ns/id/${SecondExit}=\r\nr exittwo wsLCwsLCwsLCwsLCwsLCwsLCwsI AAAAAAAAAAAAAAAAAAAAAAAAAAA 2038-01-01 00:00:00 203.0.113.2 9001 0\r\n"
            + "a [2001:db8::2]:9001\r\ns Exit Fast Running Valid\r\nw Bandwidth=1000\r\n.\r\n250 OK\r\n",
            await control.AskAsync("GETINFO ns/id/$" + SecondExit));
        Assert.Equal("552 Unrecognized key \"ns/id/" + Print("D1") + "\"\r\n", await control.AskAsync("GETINFO ns/id/" + Print("D1")));
        Assert.Equal("551 Data not decodeable as hex\r\n", await control.AskAsync("GETINFO ns/id/exitone"));
    }

    [Fact]
    public async Task Knows_no_relay_before_the_list_is_there()
    {
        var tor = _lab.Start(ReadyScripts.StuckAt10);
        using var control = await FakeTorLab.LoggedInAsync(tor);
        Assert.Equal("", await control.InfoAsync("ns/id/" + SecondExit));
    }

    [Fact]
    public async Task Traffic_comes_every_second()
    {
        await using var server = new LocalServer();
        var tor = _lab.Start(_lab.Torrc(), ReadyScripts.GoodDirectStart.Reaches("example.org", server.EndPoint), _clock);
        using var control = await FakeTorLab.ReadyAsync(tor);
        using var app = await FakeTorLab.AppAsync(tor);
        await app.ConnectToAsync("example.org", 80);
        await app.EchoAsync("12345");
        await control.AskAsync("SETEVENTS BW");
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal("650 BW 5 5\r\n", await control.NextEventAsync());
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal("650 BW 0 0\r\n", await control.NextEventAsync());
        Assert.Equal("5", await control.InfoAsync("traffic/read"));
    }

    [Fact]
    public async Task Events_never_land_inside_of_a_reply()
    {
        var tor = _lab.Start(ReadyScripts.GoodDirectStart);
        using var control = await FakeTorLab.ReadyAsync(tor);
        await control.AskAsync("SETEVENTS NOTICE");
        var noise = tor.PlayAsync([.. Enumerable.Range(0, 2000).Select(i => new LogLine(LogLevel.Notice, $"line {i}"))]);
        for (int i = 0; i < 200; i++)
            Assert.StartsWith("r exittwo", await control.InfoAsync("ns/id/" + SecondExit), StringComparison.Ordinal);
        await noise;
        for (int i = 0; i < 2000; i++)
            Assert.Equal($"650 NOTICE line {i}\r\n", await control.NextEventAsync());
    }

    [Fact]
    public async Task What_a_command_causes_is_told_after_its_reply()
    {
        var tor = _lab.Start(ReadyScripts.GoodDirectStart);
        using var control = await FakeTorLab.ReadyAsync(tor);
        await control.AskAsync("SETEVENTS CIRC CONF_CHANGED");
        await control.SendAsync("CLOSECIRCUIT 1\r\n");
        Assert.Equal("250 OK\r\n", await control.ReadMessageAsync());
        string closed = await control.NextEventAsync();
        Assert.StartsWith("650 CIRC 1 CLOSED $A1", closed, StringComparison.Ordinal);
        Assert.EndsWith(" REASON=REQUESTED\r\n", closed, StringComparison.Ordinal);
        Assert.Equal("250 OK\r\n", await control.AskAsync("SETCONF ExitNodes=\"{de}\" StrictNodes=1"));
        Assert.Equal("650-CONF_CHANGED\r\n650-ExitNodes={de}\r\n650-StrictNodes=1\r\n650 OK\r\n", await control.EventWithAsync("CONF_CHANGED"));
    }

    [Fact]
    public async Task A_refused_change_changes_nothing()
    {
        using var control = await FakeTorLab.LoggedInAsync(_lab.Start(new TorScript(), "MaxCircuitDirtiness 60"));
        Assert.StartsWith("513", await control.AskAsync("SETCONF MaxCircuitDirtiness=90 ExitNodes={swe}"), StringComparison.Ordinal);
        Assert.StartsWith("513", await control.AskAsync("SETCONF MaxCircuitDirtiness=90 UseBridges=1"), StringComparison.Ordinal);
        Assert.Equal("250-MaxCircuitDirtiness=60\r\n250 UseBridges\r\n", await control.AskAsync("GETCONF MaxCircuitDirtiness UseBridges"));
        Assert.Equal("250 OK\r\n", await control.AskAsync("RESETCONF MaxCircuitDirtiness"));
        Assert.Equal("250 MaxCircuitDirtiness\r\n", await control.AskAsync("GETCONF MaxCircuitDirtiness"));
    }

    [Fact]
    public async Task The_socks_port_can_move_while_it_runs()
    {
        var tor = _lab.Start(ReadyScripts.GoodDirectStart);
        using var control = await FakeTorLab.ReadyAsync(tor);
        var old = tor.SocksPort;
        int port = FakeTorLab.FreePort();
        Assert.Equal("250 OK\r\n", await control.AskAsync($"SETCONF SocksPort={port}"));
        Assert.Equal(port, tor.SocksPort.Port);
        Assert.Contains(tor.LogLines, line => line.EndsWith($"[notice] Closing no-longer-configured Socks listener on {old}", StringComparison.Ordinal));
        using var app = await FakeTorLab.AppAsync(tor);
        await app.GreetAsync();
        await Assert.ThrowsAnyAsync<SocketException>(() => RawSocks.ConnectAsync(old));
    }

    /// <summary>Tor keeps an open port that still fits and does not look at the flags. New flags need another port.</summary>
    [Theory]
    [InlineData("auto")]
    [InlineData("{port}")]
    public async Task An_open_port_keeps_its_old_flags(string port)
    {
        var tor = _lab.Start(ReadyScripts.GoodDirectStart);
        using var control = await FakeTorLab.ReadyAsync(tor);
        var old = tor.SocksPort;
        port = port.Replace("{port}", $"{old.Port}", StringComparison.Ordinal);
        Assert.Equal("250 OK\r\n", await control.AskAsync($"SETCONF SocksPort=\"{port} PreferSOCKSNoAuth\""));
        Assert.Equal(old, tor.SocksPort);
        using var app = await FakeTorLab.AppAsync(tor);
        await app.SendAsync(5, 2, 0, 2);
        Assert.Equal([5, 2], await app.ReadAsync(2));
    }

    /// <summary>Tor closes the old port even if it can not have the new one.</summary>
    [Fact]
    public async Task A_socks_port_that_is_in_use_costs_the_old_one()
    {
        await using var other = new LocalServer();
        int port = FakeTorLab.FreePort();
        var tor = _lab.Start($"DataDirectory {_lab.DataDirectory}\nSocksPort {port}\nControlPort auto\n", ReadyScripts.GoodDirectStart);
        using var control = await FakeTorLab.ReadyAsync(tor);
        Assert.Equal(
            "553 Unable to set option: Failed to bind one of the listener ports.\r\n",
            await control.AskAsync($"SETCONF SocksPort={other.EndPoint.Port}"));
        Assert.Equal($"250 SocksPort={port}\r\n", await control.AskAsync("GETCONF SocksPort"));
        Assert.Equal("", await control.InfoAsync("net/listeners/socks"));
    }

    /// <summary>A new exit or a new identity is seen in the list of circuits at once, not only when an app asks for something.</summary>
    [Fact]
    public async Task Always_has_a_circuit_in_stock()
    {
        await using var server = new LocalServer();
        var tor = _lab.Start(ReadyScripts.GoodDirectStart.Reaches("example.org", server.EndPoint), _lab.GeoIpLine());
        using var control = await FakeTorLab.ReadyAsync(tor);
        await control.AskAsync("SETEVENTS STREAM");
        Assert.Equal(["1 exitone"], await ExitsAsync());
        await control.AskAsync("SETCONF ExitNodes=\"{us}\"");
        Assert.Equal(["2 exitthree"], await ExitsAsync());
        using (var app = await FakeTorLab.AppAsync(tor))
            await app.ConnectToAsync("example.org", 443);
        await control.EventWithAsync("STREAM 1 CLOSED");
        Assert.Equal(["2 exitthree", "3 exitthree"], await ExitsAsync());
        await control.AskAsync("CLOSECIRCUIT 3");
        Assert.Equal(["2 exitthree", "4 exitthree"], await ExitsAsync());
        await control.AskAsync("SIGNAL NEWNYM");
        Assert.Equal(["4 exitthree"], await ExitsAsync());
        await control.AskAsync("SETCONF StrictNodes=1");
        Assert.Equal(["5 exitthree"], await ExitsAsync());

        async Task<IEnumerable<string>> ExitsAsync() => (await control.InfoAsync("circuit-status")).Split("\r\n")
            .Select(line => $"{line.Split(' ')[0]} {line.Split(' ')[2].Split('~')[^1]}");
    }

    /// <summary>The controller still sends changes while FakeTor ends. A port that opens too late would be in the way of the next test.</summary>
    [Fact]
    public async Task No_port_is_open_after_the_end()
    {
        for (int i = 0; i < 40; i++)
        {
            var tor = _lab.Start(new TorScript());
            using var control = await FakeTorLab.LoggedInAsync(tor);
            int port = FakeTorLab.FreePort();
            await control.SendAsync(string.Concat(Enumerable.Repeat($"SETCONF SocksPort={port}\r\nSETCONF SocksPort=0\r\n", 20)));
            await tor.DisposeAsync();
            using var probe = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
            probe.Start();
        }
    }

    /// <summary>Tor makes a new identity at most every ten seconds, the rest is merged into one that waits.</summary>
    [Fact]
    public async Task New_identities_come_at_most_every_ten_seconds()
    {
        var tor = _lab.Start(_lab.Torrc(), ReadyScripts.GoodDirectStart, _clock);
        using var control = await FakeTorLab.ReadyAsync(tor);
        await control.AskAsync("SETEVENTS SIGNAL NOTICE");
        Assert.Equal("250 OK\r\n", await control.AskAsync("SIGNAL NEWNYM"));
        Assert.Equal("650 SIGNAL NEWNYM\r\n", await control.NextEventAsync());

        _clock.Advance(TimeSpan.FromSeconds(4));
        Assert.Equal("250 OK\r\n", await control.AskAsync("SIGNAL NEWNYM"));
        Assert.Equal("250 OK\r\n", await control.AskAsync("SIGNAL NEWNYM"));
        for (int i = 0; i < 2; i++)
            Assert.Equal("650 NOTICE Rate limiting NEWNYM request: delaying by 6 second(s)\r\n", await control.NextEventAsync());

        _clock.Advance(TimeSpan.FromSeconds(5));
        await control.AskAsync("SETEVENTS SIGNAL BW");
        _clock.Advance(TimeSpan.FromSeconds(1));
        string[] both = [await control.NextEventAsync(), await control.NextEventAsync()];
        Assert.Equal(["650 BW 0 0\r\n", "650 SIGNAL NEWNYM\r\n"], both.Order());
        _clock.Advance(TimeSpan.FromSeconds(20));
        Assert.Equal("650 BW 0 0\r\n", await control.NextEventAsync());
        Assert.Equal("250 OK\r\n", await control.AskAsync("SIGNAL NEWNYM"));
        await control.EventWithAsync("SIGNAL NEWNYM");
    }

    [Theory]
    [InlineData("SHUTDOWN", "Interrupt: exiting cleanly.")]
    [InlineData("HALT", "Catching signal TERM, exiting cleanly.")]
    public async Task Ends_in_peace_after_a_signal(string signal, string lastLine)
    {
        string portFile = Path.Combine(_lab.Folder, "port");
        var tor = _lab.Start(ReadyScripts.GoodDirectStart, "CookieAuthentication 1", "ControlPortWriteToFile " + portFile);
        Assert.Equal($"PORT={tor.ControlPort}\n", await File.ReadAllTextAsync(portFile, TestContext.Current.CancellationToken));
        using var control = await RawControl.ConnectAsync(tor.ControlPort);
        string cookie = Path.Combine(_lab.DataDirectory, "control_auth_cookie");
        await control.AskAsync("AUTHENTICATE " + Convert.ToHexString(File.ReadAllBytes(cookie)));

        Assert.Equal("250 OK\r\n", await control.AskAsync("SIGNAL " + signal));
        Assert.Null(await control.ReadMessageAsync());
        Assert.Equal(0, await FakeTorLab.ExitCodeAsync(tor));
        Assert.EndsWith(lastLine, tor.LogLines[^1], StringComparison.Ordinal);
        Assert.False(File.Exists(portFile));
        Assert.False(File.Exists(cookie));
    }

    [Fact]
    public async Task A_crash_leaves_the_old_port_file_behind()
    {
        string portFile = Path.Combine(_lab.Folder, "port");
        var tor = _lab.Start(ReadyScripts.GoodDirectStart, "ControlPortWriteToFile " + portFile);
        await tor.PlayAsync(new Crash(3));
        Assert.Equal(3, await FakeTorLab.ExitCodeAsync(tor));
        Assert.True(File.Exists(portFile));
    }

    /// <summary>Tor runs on without the file. Whoever waits for it needs a limit.</summary>
    [Fact]
    public async Task A_port_file_that_can_not_be_written_is_only_a_warning()
    {
        var tor = _lab.Start(ReadyScripts.GoodDirectStart, $"ControlPortWriteToFile {_lab.Folder}/missing/port");
        using var control = await FakeTorLab.ReadyAsync(tor);
        Assert.Contains(tor.LogLines, line => line.EndsWith("/missing/port) for writing: No such file or directory", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_cookie_that_can_not_be_written_ends_the_start()
    {
        int port = FakeTorLab.FreePort();
        var tor = _lab.Start(
            $"DataDirectory {_lab.DataDirectory}\nSocksPort {port}\nCookieAuthentication 1\nCookieAuthFile {_lab.Folder}/missing/cookie\n",
            ReadyScripts.GoodDirectStart);
        Assert.Equal(1, await FakeTorLab.ExitCodeAsync(tor));
        Assert.Contains(tor.LogLines, line => line.EndsWith("[warn] Error creating control cookie authentication file.", StringComparison.Ordinal));
        using var probe = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
        probe.Start();
    }

    [Fact]
    public async Task Ends_with_the_connection_of_its_owner()
    {
        var tor = _lab.Start(ReadyScripts.GoodDirectStart);
        using (await FakeTorLab.LoggedInAsync(tor))
        {
            // Not the owner, so nothing happens when it leaves.
        }
        using var control = await FakeTorLab.LoggedInAsync(tor);
        using (var owner = await FakeTorLab.LoggedInAsync(tor))
            Assert.Equal("250 OK\r\n", await owner.AskAsync("TAKEOWNERSHIP"));
        Assert.Equal(0, await FakeTorLab.ExitCodeAsync(tor));
        Assert.EndsWith("Owning controller connection has closed -- exiting now.", tor.LogLines[^2], StringComparison.Ordinal);
        Assert.EndsWith("Catching signal TERM, exiting cleanly.", tor.LogLines[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Answers_wrongly_on_request()
    {
        var tor = _lab.Start(new TorScript().With(
            new ScriptedAnswer("GETINFO version", "250-ver", Times: 1),
            new ScriptedAnswer("GETINFO traffic", "250-traffic/read=12", ThenClose: true),
            new ScriptedAnswer("SIGNAL", "")));
        using var control = await FakeTorLab.LoggedInAsync(tor);
        // The cut off line runs into the next reply, as it would on a real connection.
        await control.SendAsync("GETINFO version\r\n");
        Assert.Equal("250-ver250-version=0.4.9.18\r\n250 OK\r\n", await control.AskAsync("GETINFO version"));
        await control.SendAsync("SIGNAL NEWNYM\r\n");
        Assert.Equal("250 OK\r\n", await control.AskAsync("SETEVENTS"));
        await control.SendAsync("GETINFO traffic/read\r\n");
        Assert.Equal("250-traffic/read=12\r\n", await control.ReadMessageAsync());
        Assert.Null(await control.ReadMessageAsync());
    }

    public ValueTask DisposeAsync() => _lab.DisposeAsync();

    private static string Print(string two) => string.Concat(Enumerable.Repeat(two, 20));
}
