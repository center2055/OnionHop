using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using FakeTor.Scripts;
using FakeTor.Socks;

namespace OnionHop.Tests.FakeTorTests;

/// <summary>What an app sees at the SOCKS port, and what FakeTor writes down about it.</summary>
public sealed class SocksPortTests : IAsyncDisposable
{
    private static readonly byte[] Good = [5, 0, 0, 1, 0, 0, 0, 0, 0, 0];
    private static readonly byte[] Refused = [5, 5, 0, 1, 0, 0, 0, 0, 0, 0];

    private readonly FakeTorLab _lab = new();
    private readonly LocalServer _server = new();
    private readonly FastClock _clock = new();

    private TorScript Script => ReadyScripts.GoodDirectStart.Reaches("example.org", _server.EndPoint);

    [Fact]
    public async Task Reaches_a_site_by_its_name()
    {
        var tor = _lab.Start(Script);
        using var app = await FakeTorLab.AppAsync(tor);
        Assert.Equal(Good, await app.ConnectToAsync("Example.org", 443));
        Assert.Equal("hello", await app.EchoAsync("hello"));
        var request = Assert.Single(tor.Requests);
        Assert.Equal(new SocksRequest(SocksCommand.Connect, "Example.org", 443, null, null), request);
        Assert.True(request.IsByName);
    }

    /// <summary>An app that looks names up itself is seen here, because it asks for an address.</summary>
    [Fact]
    public async Task Reaches_an_address_and_shows_that_it_was_one()
    {
        var tor = _lab.Start(Script.Reaches("192.0.2.80", _server.EndPoint).Reaches("2001:db8::80", _server.EndPoint));
        using var app = await FakeTorLab.AppAsync(tor);
        Assert.Equal(Good, await app.ConnectToAsync("192.0.2.80", 443));
        using var app6 = await FakeTorLab.AppAsync(tor);
        Assert.Equal([5, 0, 0, 4, .. new byte[18]], await app6.ConnectToAsync("2001:db8::80", 443));
        Assert.Equal("hello", await app6.EchoAsync("hello"));
        Assert.All(tor.Requests, request => Assert.False(request.IsByName));
    }

    [Theory]
    [InlineData("example.com", 443)]
    [InlineData("198.51.100.7", 443)]
    [InlineData("example.net", 444)]
    public async Task Refuses_everything_that_the_script_does_not_name(string host, int port)
    {
        var tor = _lab.Start(Script.With(new TorSite("example.net") { Port = 443, Server = _server.EndPoint }));
        using var app = await FakeTorLab.AppAsync(tor);
        Assert.Equal(Refused, await app.ConnectToAsync(host, port));
        Assert.Empty(await app.ReadToEndAsync());
        Assert.Equal(host, Assert.Single(tor.Requests).Host);
        Assert.Equal(0, _server.Connections);
    }

    [Theory]
    [InlineData("MISC", 1)]
    [InlineData("EXITPOLICY", 2)]
    [InlineData("NET_UNREACHABLE", 3)]
    [InlineData("RESOLVEFAILED", 4)]
    [InlineData("NOROUTE", 4)]
    [InlineData("CONNECTREFUSED", 5)]
    [InlineData("TIMEOUT", 6)]
    [InlineData("INTERNAL", 1)]
    public async Task Has_a_code_for_every_reason(string reason, byte code)
    {
        var tor = _lab.Start(Script.With(new TorSite("example.net") { Server = _server.EndPoint, Fails = reason }));
        using var control = await FakeTorLab.ReadyAsync(tor);
        await control.AskAsync("SETEVENTS STREAM");
        using var app = await FakeTorLab.AppAsync(tor);
        Assert.Equal(code, (await app.ConnectToAsync("example.net", 443))[1]);
        Assert.Contains($"650 STREAM 1 FAILED 1 example.net:443 REASON=END REMOTE_REASON={reason} ", await control.EventWithAsync("FAILED"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData((byte)2, (byte)7)]
    [InlineData((byte)3, (byte)7)]
    [InlineData((byte)0xF1, (byte)8)]
    public async Task Refuses_commands_that_tor_does_not_know(byte command, byte code)
    {
        using var app = await FakeTorLab.AppAsync(_lab.Start(Script));
        await app.GreetAsync();
        Assert.Equal(code, (await app.RequestAsync(command, RawSocks.Target("example.org", 443)))[1]);
    }

    [Fact]
    public async Task Refuses_a_broken_address_and_a_broken_name()
    {
        var tor = _lab.Start(Script);
        using var app = await FakeTorLab.AppAsync(tor);
        await app.GreetAsync();
        Assert.Equal(8, (await app.RequestAsync(1, [9, 0, 0]))[1]);
        using var second = await FakeTorLab.AppAsync(tor);
        Assert.Equal(1, (await second.ConnectToAsync("exa mple.org", 443))[1]);
    }

    [Fact]
    public async Task Refuses_a_greeting_without_a_usable_method()
    {
        using var app = await FakeTorLab.AppAsync(_lab.Start(Script));
        await app.SendAsync(5, 1, 1);
        Assert.Equal([5, 0xFF], await app.ReadToEndAsync());
    }

    [Theory]
    [InlineData("", 2)]
    [InlineData("PreferSOCKSNoAuth", 0)]
    [InlineData("NoIsolateSOCKSAuth", 0)]
    public async Task Prefers_a_login_unless_the_torrc_says_no(string flag, byte method)
    {
        var tor = _lab.Start($"DataDirectory {_lab.DataDirectory}\nSocksPort auto {flag}\n", Script);
        using var app = await FakeTorLab.AppAsync(tor);
        await app.SendAsync(5, 2, 0, 2);
        Assert.Equal([5, method], await app.ReadAsync(2));
    }

    /// <summary>Whoever only looks if the port is open must not break it for the others.</summary>
    [Fact]
    public async Task Survives_apps_that_are_gone_before_they_are_heard()
    {
        var tor = _lab.Start(Script);
        for (int i = 0; i < 200; i++)
        {
            using var hasty = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { LingerState = new(true, 0) };
            await hasty.ConnectAsync(tor.SocksPort, TestContext.Current.CancellationToken);
        }
        using var app = await FakeTorLab.AppAsync(tor);
        Assert.Equal(Good, await app.ConnectToAsync("example.org", 443));
    }

    [Fact]
    public async Task Tells_a_browser_that_it_is_no_web_proxy()
    {
        using var app = await FakeTorLab.AppAsync(_lab.Start(Script));
        await app.SendAsync("GET / HTTP/1.1\r\n\r\n"u8.ToArray());
        Assert.StartsWith("HTTP/1.0 501 Tor is not an HTTP Proxy\r\n", Encoding.ASCII.GetString(await app.ReadToEndAsync()), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Looks_up_names_and_addresses()
    {
        var tor = _lab.Start(Script.With(
            new TorSite("example.net") { Address = "203.0.113.80" },
            new TorSite("six.example") { Address = "2001:db8::80" }));
        Assert.Equal([5, 0, 0, 1, 203, 0, 113, 80, 0, 0], await AskAsync(app => app.ResolveAsync("example.net")));
        Assert.Equal([5, 0, 0, 4, 0x20, 1, 0x0D, 0xB8, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x80, 0, 0], await AskAsync(app => app.ResolveAsync("six.example")));
        Assert.Equal([5, 0, 0, 1, 198, 51, 100, 7, 0, 0], await AskAsync(app => app.ResolveAsync("198.51.100.7")));
        Assert.Equal([5, 4, 0, 0, 0, 0, 0, 0, 0, 0], await AskAsync(app => app.ResolveAsync("example.com")));
        Assert.Equal([5, 0, 0, 3, 11, .. "example.net"u8, 0, 0], await AskAsync(app => app.ResolvePtrAsync("203.0.113.80")));
        Assert.Equal([SocksCommand.Resolve, SocksCommand.Resolve, SocksCommand.Resolve, SocksCommand.Resolve, SocksCommand.ResolvePtr], tor.Requests.Select(r => r.Command));

        async Task<byte[]> AskAsync(Func<RawSocks, Task<byte[]>> question)
        {
            using var app = await FakeTorLab.AppAsync(tor);
            return await question(app);
        }
    }

    [Fact]
    public async Task Every_login_has_its_own_circuit()
    {
        var tor = _lab.Start(Script);
        using var control = await FakeTorLab.ReadyAsync(tor);
        using var first = await FakeTorLab.AppAsync(tor);
        using var again = await FakeTorLab.AppAsync(tor);
        using var second = await FakeTorLab.AppAsync(tor);
        using var without = await FakeTorLab.AppAsync(tor);
        await first.ConnectToAsync("example.org", 443, "app one", "x");
        await again.ConnectToAsync("example.org", 443, "app one", "x");
        await second.ConnectToAsync("example.org", 443, "app two", "x");
        await without.ConnectToAsync("example.org", 443);

        Assert.Equal(["app one", "app one", "app two", null], tor.Requests.Select(request => request.User));
        string[] circuits = (await control.InfoAsync("stream-status")).Split("\r\n");
        Assert.Equal(
            ["1 SUCCEEDED 1 192.0.2.80:443", "2 SUCCEEDED 1 192.0.2.80:443", "3 SUCCEEDED 2 192.0.2.80:443", "4 SUCCEEDED 3 192.0.2.80:443"],
            circuits);
        string status = await control.InfoAsync("circuit-status");
        Assert.Contains("SOCKS_USERNAME=\"app one\" SOCKS_PASSWORD=\"x\"", status.Split("\r\n")[0], StringComparison.Ordinal);
        Assert.DoesNotContain("SOCKS_USERNAME", status.Split("\r\n")[2], StringComparison.Ordinal);
    }

    /// <summary>Whoever shares Tor with the home network gives every device its own route (#85, #89).</summary>
    [Theory]
    [InlineData("", "1", "2", "1")]
    [InlineData("NoIsolateClientAddr", "1", "1", "1")]
    public async Task Every_device_has_its_own_circuit(string flag, params string[] circuits)
    {
        Assert.SkipWhen(OperatingSystem.IsMacOS(), "macOS has only one address of its own without a change of the system.");
        var tor = _lab.Start($"DataDirectory {_lab.DataDirectory}\nControlPort auto\nSocksPort auto {flag}\n", Script);
        using var control = await FakeTorLab.ReadyAsync(tor);
        using var phone = await RawSocks.ConnectAsync(tor.SocksPort, IPAddress.Parse("127.0.0.2"));
        using var tablet = await RawSocks.ConnectAsync(tor.SocksPort, IPAddress.Parse("127.0.0.3"));
        using var phoneAgain = await RawSocks.ConnectAsync(tor.SocksPort, IPAddress.Parse("127.0.0.2"));
        await phone.ConnectToAsync("example.org", 443);
        await tablet.ConnectToAsync("example.org", 443);
        await phoneAgain.ConnectToAsync("example.org", 443);
        Assert.Equal(circuits, (await control.InfoAsync("stream-status")).Split("\r\n").Select(line => line.Split(' ')[2]));
    }

    /// <summary>The torrc can switch the own route of each app off by mistake, and a test has to see that.</summary>
    [Fact]
    public async Task One_flag_puts_all_logins_on_one_circuit()
    {
        var tor = _lab.Start($"DataDirectory {_lab.DataDirectory}\nControlPort auto\nSocksPort auto NoIsolateSOCKSAuth\n", Script);
        using var control = await FakeTorLab.ReadyAsync(tor);
        using var first = await FakeTorLab.AppAsync(tor);
        using var second = await FakeTorLab.AppAsync(tor);
        await first.ConnectToAsync("example.org", 443, "one", "x");
        await second.ConnectToAsync("example.org", 443, "two", "x");
        Assert.Equal("1 SUCCEEDED 1 192.0.2.80:443\r\n2 SUCCEEDED 1 192.0.2.80:443", await control.InfoAsync("stream-status"));
    }

    [Fact]
    public async Task Closing_the_circuit_of_an_app_gives_it_a_new_route()
    {
        var tor = _lab.Start(Script);
        using var control = await FakeTorLab.ReadyAsync(tor);
        await control.AskAsync("SETEVENTS STREAM CIRC");
        using var app = await FakeTorLab.AppAsync(tor);
        await app.ConnectToAsync("example.org", 443, "app", "x");
        using var other = await FakeTorLab.AppAsync(tor);
        await other.ConnectToAsync("example.org", 443, "other", "x");

        Assert.Equal("250 OK\r\n", await control.AskAsync("CLOSECIRCUIT 1"));
        Assert.Empty(await app.ReadToEndAsync());
        Assert.StartsWith("650 STREAM 1 CLOSED 1 192.0.2.80:443 REASON=DESTROY ", await control.EventWithAsync("STREAM 1 CLOSED"), StringComparison.Ordinal);
        using var again = await FakeTorLab.AppAsync(tor);
        await again.ConnectToAsync("example.org", 443, "app", "x");
        Assert.Equal("2 SUCCEEDED 2 192.0.2.80:443\r\n3 SUCCEEDED 3 192.0.2.80:443", await control.InfoAsync("stream-status"));
        Assert.Equal("still here", await other.EchoAsync("still here"));
    }

    [Fact]
    public async Task A_new_identity_moves_new_connections_and_leaves_open_ones_alone()
    {
        var tor = _lab.Start(Script);
        using var control = await FakeTorLab.ReadyAsync(tor);
        using var before = await FakeTorLab.AppAsync(tor);
        await before.ConnectToAsync("example.org", 443);
        await control.AskAsync("SIGNAL NEWNYM");
        using var after = await FakeTorLab.AppAsync(tor);
        await after.ConnectToAsync("example.org", 443);
        Assert.Equal("1 SUCCEEDED 1 192.0.2.80:443\r\n2 SUCCEEDED 2 192.0.2.80:443", await control.InfoAsync("stream-status"));
        Assert.Equal("still here", await before.EchoAsync("still here"));

        await control.AskAsync("SETEVENTS CIRC");
        before.Dispose();
        Assert.StartsWith("650 CIRC 1 CLOSED ", await control.EventWithAsync("REASON=FINISHED"), StringComparison.Ordinal);
    }

    /// <summary>Both wait for the start to end. The one from before the new identity must not share its circuit with the other.</summary>
    [Fact]
    public async Task A_new_identity_also_parts_connections_that_still_wait()
    {
        var tor = _lab.Start(new TorScript { Sites = Script.Sites });
        using var control = await FakeTorLab.LoggedInAsync(tor);
        await control.AskAsync("SETEVENTS STREAM");
        using var before = await FakeTorLab.AppAsync(tor);
        var first = before.ConnectToAsync("example.org", 443, "app", "x");
        await control.EventWithAsync("STREAM 1 NEW");
        await control.AskAsync("SIGNAL NEWNYM");
        using var after = await FakeTorLab.AppAsync(tor);
        var second = after.ConnectToAsync("example.org", 443, "app", "x");
        await control.EventWithAsync("STREAM 2 NEW");
        await tor.PlayAsync(new Phase("done"));
        await Task.WhenAll(first, second);
        Assert.Equal(["1", "2"], (await control.InfoAsync("stream-status")).Split("\r\n").Select(line => line.Split(' ')[2]).Order());
    }

    [Fact]
    public async Task A_circuit_is_too_old_for_new_connections_after_a_while()
    {
        var tor = _lab.Start(_lab.Torrc("MaxCircuitDirtiness 1 minute"), Script, _clock);
        using var control = await FakeTorLab.ReadyAsync(tor);
        Assert.Equal("1", await CircuitOfNewAppAsync());
        _clock.Advance(TimeSpan.FromSeconds(59));
        Assert.Equal("1", await CircuitOfNewAppAsync());
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal("2", await CircuitOfNewAppAsync());

        async Task<string> CircuitOfNewAppAsync()
        {
            using var app = await FakeTorLab.AppAsync(tor);
            await app.ConnectToAsync("example.org", 443);
            return (await control.InfoAsync("stream-status")).Split("\r\n")[^1].Split(' ')[2];
        }
    }

    [Fact]
    public async Task Leaves_the_network_only_in_the_chosen_country()
    {
        var tor = _lab.Start(Script, _lab.GeoIpLine(), "ExitNodes {se}");
        using var control = await FakeTorLab.ReadyAsync(tor);
        for (int i = 0; i < 4; i++)
        {
            string exit = (await control.InfoAsync("circuit-status")).Split(' ')[2].Split(',')[^1];
            Assert.True(exit.EndsWith("~exitone", StringComparison.Ordinal) || exit.EndsWith("~exitfour", StringComparison.Ordinal), exit);
            await control.AskAsync($"CLOSECIRCUIT {i + 1}");
            using var app = await FakeTorLab.AppAsync(tor);
            await app.ConnectToAsync("example.org", 443);
        }

        await control.AskAsync("SETCONF ExitNodes=$C3C3C3C3C3C3C3C3C3C3C3C3C3C3C3C3C3C3C3C3");
        using var last = await FakeTorLab.AppAsync(tor);
        await last.ConnectToAsync("example.org", 443);
        Assert.Contains("~exitthree BUILD_FLAGS", await control.InfoAsync("circuit-status"), StringComparison.Ordinal);
    }

    /// <summary>Tor knows no countries without its list of addresses. Then a chosen country leaves nothing to go out by.</summary>
    [Fact]
    public async Task A_country_without_the_list_of_addresses_gives_no_circuit()
    {
        var tor = _lab.Start(_lab.Torrc("ExitNodes {se}"), Script, _clock);
        using var app = await FakeTorLab.AppAsync(tor);
        Assert.Equal(6, (await _clock.RunUntilAsync(app.ConnectToAsync("example.org", 443)))[1]);
    }

    [Fact]
    public async Task Switching_the_network_off_cuts_everything_until_it_is_on_again()
    {
        var tor = _lab.Start(Script);
        using var control = await FakeTorLab.ReadyAsync(tor);
        using var app = await FakeTorLab.AppAsync(tor);
        await app.ConnectToAsync("example.org", 443);
        await control.AskAsync("SETEVENTS STREAM CIRC STATUS_CLIENT");

        Assert.Equal("250 OK\r\n", await control.AskAsync("SETCONF DisableNetwork=1"));
        Assert.Empty(await app.ReadToEndAsync());
        Assert.EndsWith(" REASON=CHANNEL_CLOSED\r\n", await control.EventWithAsync("CIRC 1 CLOSED"), StringComparison.Ordinal);
        Assert.Contains(" REASON=HIBERNATING ", await control.EventWithAsync("STREAM 1 CLOSED"), StringComparison.Ordinal);
        Assert.Equal("0", await control.InfoAsync("status/circuit-established"));
        Assert.Equal("", await control.InfoAsync("circuit-status"));
        Assert.Equal("", await control.InfoAsync("net/listeners/socks"));

        Assert.Equal("250 OK\r\n", await control.AskAsync("SETCONF DisableNetwork=0"));
        await control.EventWithAsync("CIRCUIT_ESTABLISHED");
        Assert.Equal("1", await control.InfoAsync("status/circuit-established"));
        Assert.StartsWith("NOTICE BOOTSTRAP PROGRESS=100 ", await control.InfoAsync("status/bootstrap-phase"), StringComparison.Ordinal);
        using var again = await FakeTorLab.AppAsync(tor);
        Assert.Equal(Good, await again.ConnectToAsync("example.org", 443));
        Assert.Equal("2 SUCCEEDED 3 192.0.2.80:443", await control.InfoAsync("stream-status"));
    }

    [Fact]
    public async Task A_request_before_the_start_is_done_waits()
    {
        var tor = _lab.Start(new TorScript { Sites = Script.Sites });
        using var control = await FakeTorLab.LoggedInAsync(tor);
        await control.AskAsync("SETEVENTS STREAM");
        using var app = await FakeTorLab.AppAsync(tor);
        var reply = app.ConnectToAsync("example.org", 443);
        Assert.StartsWith("650 STREAM 1 NEW 0 example.org:443 SOURCE_ADDR=127.0.0.1:", await control.NextEventAsync(), StringComparison.Ordinal);
        Assert.Equal("1 NEW 0 example.org:443", await control.InfoAsync("stream-status"));
        Assert.False(reply.IsCompleted);
        await tor.PlayAsync(new Phase("done"));
        Assert.Equal(Good, await reply.InTimeAsync());
    }

    [Fact]
    public async Task A_request_waits_two_minutes_at_most()
    {
        var tor = _lab.Start(_lab.Torrc(), ReadyScripts.StuckAt50, _clock);
        using var app = await FakeTorLab.AppAsync(tor);
        Assert.Equal(6, (await _clock.RunUntilAsync(app.ConnectToAsync("example.org", 443)))[1]);
        Assert.InRange(_clock.Passed, TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(3));
    }

    [Fact]
    public async Task A_stream_is_gone_when_its_app_gives_up()
    {
        var tor = _lab.Start(ReadyScripts.StuckAt50);
        using var control = await FakeTorLab.LoggedInAsync(tor);
        await control.AskAsync("SETEVENTS STREAM");
        using (var app = await FakeTorLab.AppAsync(tor))
        {
            await app.GreetAsync();
            await app.SendAsync([5, 1, 0, .. RawSocks.Target("example.org", 443)]);
            await control.EventWithAsync("NEW");
        }
        Assert.StartsWith("650 STREAM 1 CLOSED 0 example.org:443 REASON=DONE ", await control.NextEventAsync(), StringComparison.Ordinal);
        Assert.Equal("", await control.InfoAsync("stream-status"));
    }

    [Fact]
    public async Task Shows_the_whole_life_of_a_connection()
    {
        const string Rest = " SOCKS_USERNAME=\"app\" SOCKS_PASSWORD=\"x\" CLIENT_PROTOCOL=SOCKS5 NYM_EPOCH=0 SESSION_GROUP=-1 "
            + "ISO_FIELDS=SOCKS_USERNAME,SOCKS_PASSWORD,CLIENTADDR,SESSION_GROUP,NYM_EPOCH\r\n";
        var tor = _lab.Start(Script);
        using var control = await FakeTorLab.ReadyAsync(tor);
        await control.AskAsync("SETEVENTS STREAM");
        using (var app = await FakeTorLab.AppAsync(tor))
            await app.ConnectToAsync("example.org", 443, "app", "x");
        string first = await control.NextEventAsync();
        Assert.StartsWith("650 STREAM 1 NEW 0 example.org:443 SOURCE_ADDR=127.0.0.1:", first, StringComparison.Ordinal);
        Assert.EndsWith(" PURPOSE=USER" + Rest, first, StringComparison.Ordinal);
        Assert.Equal("650 STREAM 1 SENTCONNECT 1 example.org:443" + Rest, await control.NextEventAsync());
        Assert.Equal("650 STREAM 1 REMAP 1 192.0.2.80:443 SOURCE=EXIT" + Rest, await control.NextEventAsync());
        Assert.Equal("650 STREAM 1 SUCCEEDED 1 192.0.2.80:443" + Rest, await control.NextEventAsync());
        Assert.Equal("650 STREAM 1 CLOSED 1 192.0.2.80:443 REASON=DONE" + Rest, await control.NextEventAsync());
    }

    [Fact]
    public async Task Takes_bytes_that_come_before_the_answer()
    {
        using var app = await FakeTorLab.AppAsync(_lab.Start(Script));
        await app.GreetAsync();
        await app.SendAsync([5, 1, 0, .. RawSocks.Target("example.org", 443), .. "early"u8]);
        Assert.Equal(Good, await app.ReadAsync(10));
        Assert.Equal("early"u8.ToArray(), await app.ReadAsync(5));
    }

    [Fact]
    public async Task A_site_can_hang_after_the_connection()
    {
        using var talkative = new TcpListener(IPAddress.Loopback, 0);
        talkative.Start();
        var tor = _lab.Start(Script.With(new TorSite("example.net") { Server = (IPEndPoint)talkative.LocalEndpoint, HangsAfterConnect = true }));
        using var app = await FakeTorLab.AppAsync(tor);
        Assert.Equal(Good, await app.ConnectToAsync("example.net", 443));
        using var site = await talkative.AcceptTcpClientAsync(TestContext.Current.CancellationToken);
        await site.GetStream().WriteAsync("welcome"u8.ToArray(), TestContext.Current.CancellationToken);
        await app.SendAsync("hello"u8.ToArray());
        var answer = app.ReadAsync(1);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.False(answer.IsCompleted);
        Assert.Equal(0, site.Available);
        app.Dispose();
        await Assert.ThrowsAnyAsync<IOException>(() => answer);
    }

    [Fact]
    public async Task A_site_can_cut_the_connection_in_the_middle()
    {
        var tor = _lab.Start(Script.With(new TorSite("example.net") { Server = _server.EndPoint, ClosesAfterBytes = 3 }));
        using var app = await FakeTorLab.AppAsync(tor);
        await app.ConnectToAsync("example.net", 443);
        await app.SendAsync("hello"u8.ToArray());
        Assert.Equal("hel"u8.ToArray(), await app.ReadToEndAsync());
    }

    [Fact]
    public async Task A_site_can_be_slow()
    {
        var tor = _lab.Start(_lab.Torrc(), Script.With(new TorSite("example.net") { Server = _server.EndPoint, BytesPerSecond = 100, Delay = TimeSpan.FromSeconds(20) }), _clock);
        using var app = await FakeTorLab.AppAsync(tor);
        await _clock.RunUntilAsync(app.ConnectToAsync("example.net", 443), secondsPerStep: 1);
        Assert.InRange(_clock.Passed, TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(30));
        var before = _clock.Passed;
        await _clock.RunUntilAsync(app.EchoAsync(new string('x', 200)), secondsPerStep: 1);
        Assert.True(_clock.Passed - before >= TimeSpan.FromSeconds(1.8), $"Only {_clock.Passed - before}");
    }

    [Fact]
    public async Task A_new_circuit_can_take_its_time()
    {
        var tor = _lab.Start(_lab.Torrc(), Script with { CircuitTime = TimeSpan.FromSeconds(30) }, _clock);
        using var control = await FakeTorLab.ReadyAsync(tor);
        await control.AskAsync("SETEVENTS CIRC");
        await control.AskAsync("CLOSECIRCUIT 1");
        await control.EventWithAsync("CLOSED");
        Assert.StartsWith("650 CIRC 2 LAUNCHED BUILD_FLAGS=NEED_CAPACITY PURPOSE=GENERAL ", await control.NextEventAsync(), StringComparison.Ordinal);
        using var app = await FakeTorLab.AppAsync(tor);
        Assert.Equal(Good, await _clock.RunUntilAsync(app.ConnectToAsync("example.org", 443, "app", "x")));
        Assert.InRange(_clock.Passed, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60));
        string[] rest = [await control.NextEventAsync(), await control.NextEventAsync(), await control.NextEventAsync(), await control.NextEventAsync()];
        Assert.Equal(["EXTENDED", "EXTENDED", "EXTENDED", "BUILT"], rest.Select(line => line.Split(' ')[3]));
        Assert.Equal([0, 1, 2, 2], rest.Select(line => line.Split(' ')[4].Count(c => c == ',')));
    }

    [Theory]
    [InlineData("10.0.0.1")]
    [InlineData("192.168.1.1")]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    [InlineData("fe80::1")]
    [InlineData("localhost")]
    [InlineData("printer.local")]
    public async Task Never_goes_to_the_home_network(string address)
    {
        var tor = _lab.Start(Script.Reaches(address, _server.EndPoint));
        using var app = await FakeTorLab.AppAsync(tor);
        Assert.Equal(1, (await app.ConnectToAsync(address, 80))[1]);
        Assert.Equal(0, _server.Connections);
    }

    /// <summary>The server takes nothing, so FakeTor is in the middle of writing when the circuit goes. The app only sees the end.</summary>
    [Fact]
    public async Task A_circuit_can_close_in_the_middle_of_sending()
    {
        using var deaf = new TcpListener(IPAddress.Loopback, 0);
        deaf.Start();
        var tor = _lab.Start(ReadyScripts.GoodDirectStart.Reaches("example.org", (IPEndPoint)deaf.LocalEndpoint));
        using var control = await FakeTorLab.ReadyAsync(tor);
        using (var app = await FakeTorLab.AppAsync(tor))
        {
            await app.ConnectToAsync("example.org", 443);
            var sending = app.SendAsync(new byte[30_000_000]);
            await Task.Delay(200, TestContext.Current.CancellationToken);
            Assert.InRange(int.Parse(await control.InfoAsync("traffic/written"), CultureInfo.InvariantCulture), 1, 29_999_999);
            await control.AskAsync("CLOSECIRCUIT 1");
            await sending.InTimeAsync();
            Assert.Empty(await app.ReadToEndAsync());
        }
        await control.AskAsync("SIGNAL HALT");
        Assert.Equal(0, await FakeTorLab.ExitCodeAsync(tor));
    }

    [Fact]
    public async Task Sends_much_data_without_a_mistake()
    {
        var tor = _lab.Start(Script);
        using var app = await FakeTorLab.AppAsync(tor);
        await app.ConnectToAsync("example.org", 443);
        byte[] data = new byte[3_000_000];
        new Random(1).NextBytes(data);
        var sending = app.SendAsync(data);
        Assert.Equal(data, await app.ReadAsync(data.Length));
        await sending.InTimeAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _lab.DisposeAsync();
        await _server.DisposeAsync();
    }
}
