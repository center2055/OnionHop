using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using FakeTor;
using FakeTor.Scripts;

namespace OnionHop.Tests.FakeTorTests;

/// <summary>The ready scripts, seen from the control port and from the log.</summary>
public sealed class StartTests : IAsyncDisposable
{
    private readonly FakeTorLab _lab = new();
    private readonly FastClock _clock = new();

    [Fact]
    public async Task A_good_start_goes_up_to_100_percent()
    {
        var tor = _lab.Start(ReadyScripts.GoodDirectStart);
        using var control = await FakeTorLab.LoggedInAsync(tor);
        Assert.Equal("NOTICE BOOTSTRAP PROGRESS=100 TAG=done SUMMARY=\"Done\"", await PhaseAsync(control, "PROGRESS=100"));
        Assert.Equal("1", await control.InfoAsync("status/circuit-established"));
        Assert.Equal("1", await control.InfoAsync("status/enough-dir-info"));
        Assert.Equal("up", await control.InfoAsync("network-liveness"));
        Assert.Equal(
            [0, 5, 10, 14, 15, 20, 25, 30, 40, 45, 50, 75, 90, 95, 100],
            tor.LogLines.Where(line => line.Contains("Bootstrapped ", StringComparison.Ordinal)).Select(Percent));
        Assert.EndsWith(" [notice] Bootstrapped 100% (done): Done", tor.LogLines[^1], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(nameof(ReadyScripts.StuckAt10), "PROGRESS=10 TAG=conn_done SUMMARY=\"Connected to a relay\"")]
    [InlineData(nameof(ReadyScripts.StuckAt50), "PROGRESS=50 TAG=loading_descriptors SUMMARY=\"Loading relay descriptors\"")]
    public async Task A_start_that_is_stuck_never_gets_a_circuit(string script, string phase)
    {
        var tor = _lab.Start(_lab.Torrc(), ReadyScripts.ByName[script], _clock);
        using var control = await FakeTorLab.LoggedInAsync(tor);
        Assert.Equal("NOTICE BOOTSTRAP " + phase, await PhaseAsync(control, phase));
        _clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal("NOTICE BOOTSTRAP " + phase, await control.InfoAsync("status/bootstrap-phase"));
        Assert.Equal("0", await control.InfoAsync("status/circuit-established"));
        Assert.Equal("", await control.InfoAsync("circuit-status"));
    }

    /// <summary>The log lines and the events have the words that a real start with a wrong clock gives.</summary>
    [Fact]
    public async Task A_wrong_clock_is_told_in_three_ways()
    {
        var tor = _lab.Start(_lab.Torrc(), ReadyScripts.StuckAt10);
        using var control = await FakeTorLab.LoggedInAsync(tor);
        await PhaseAsync(control, "PROGRESS=10");
        await control.AskAsync("SETEVENTS STATUS_GENERAL STATUS_CLIENT WARN");
        await tor.PlayAsync([.. ReadyScripts.ClockWrong.Steps.TakeLast(2)]);

        Assert.StartsWith("650 STATUS_CLIENT NOTICE BOOTSTRAP PROGRESS=14", await control.NextEventAsync(), StringComparison.Ordinal);
        Assert.Contains("It seems that our clock is behind by 3 hours, 0 minutes, or that theirs is ahead.", await control.NextEventAsync(), StringComparison.Ordinal);
        Assert.Equal("650 STATUS_GENERAL WARN CLOCK_SKEW SKEW=-10800 SOURCE=OR:192.0.2.1:9001\r\n", await control.NextEventAsync());
        Assert.Equal(
            "650 STATUS_CLIENT WARN BOOTSTRAP PROGRESS=14 TAG=handshake SUMMARY=\"Handshaking with a relay\" "
            + "WARNING=\"Clock skew -10800 in NETINFO cell from OR\" REASON=CLOCK_SKEW COUNT=1 RECOMMENDATION=warn "
            + "HOSTID=\"A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1\" HOSTADDR=\"192.0.2.1:9001\"\r\n",
            await control.NextEventAsync());
    }

    [Fact]
    public async Task A_refused_bridge_is_named_with_its_address()
    {
        const string Print = "0123456789ABCDEF0123456789ABCDEF01234567";
        var tor = _lab.Start(
            ReadyScripts.BridgeRefused,
            "UseBridges 1",
            "ClientTransportPlugin obfs4 exec lyrebird",
            $"Bridge obfs4 192.0.2.7:443 {Print} cert=abc iat-mode=0");
        using var control = await FakeTorLab.LoggedInAsync(tor);
        Assert.Equal(
            "WARN BOOTSTRAP PROGRESS=2 TAG=conn_done_pt SUMMARY=\"Connected to pluggable transport\" WARNING=\"DONE\" REASON=DONE COUNT=1 "
            + $"RECOMMENDATION=warn HOSTID=\"{Print}\" HOSTADDR=\"192.0.2.7:443\"",
            await PhaseAsync(control, "WARN"));
        Assert.Contains("general SOCKS server failure", tor.LogLines[^2], StringComparison.Ordinal);
        Assert.EndsWith(
            "[warn] Problem bootstrapping. Stuck at 2% (conn_done_pt): Connected to pluggable transport. "
            + $"(DONE; DONE; count 1; recommendation warn; host {Print} at 192.0.2.7:443)",
            tor.LogLines[^1],
            StringComparison.Ordinal);
    }

    /// <summary>Such a torrc looks good, and only the start shows that no bridge can ever be reached.</summary>
    [Fact]
    public async Task A_bridge_without_a_line_for_its_transport_never_gets_further()
    {
        const string Bridge = "Bridge webtunnel 192.0.2.7:443 url=https://example.org/path";
        var tor = _lab.Start(ReadyScripts.GoodBridgeStart, "UseBridges 1", "ClientTransportPlugin obfs4 exec lyrebird", Bridge);
        using var control = await FakeTorLab.LoggedInAsync(tor);
        Assert.Equal(
            "WARN BOOTSTRAP PROGRESS=0 TAG=starting SUMMARY=\"Starting\" WARNING=\"Can't connect to bridge\" REASON=PT_MISSING COUNT=1 "
            + "RECOMMENDATION=warn HOSTID=\"?\" HOSTADDR=\"192.0.2.7:443\"",
            await control.InfoAsync("status/bootstrap-phase"));
        Assert.Contains(tor.LogLines, line => line.Contains("we can't find a pluggable transport proxy supporting 'webtunnel'.", StringComparison.Ordinal));

        Assert.Equal("250 OK\r\n", await control.AskAsync("SETCONF ClientTransportPlugin=\"obfs4,webtunnel exec lyrebird\""));
        await PhaseAsync(control, "PROGRESS=100");
    }

    [Fact]
    public async Task One_bridge_that_works_is_enough()
    {
        var tor = _lab.Start(ReadyScripts.GoodBridgeStart, "UseBridges 1", "Bridge webtunnel 192.0.2.7:443 url=https://example.org/path", "Bridge 192.0.2.8:443");
        using var control = await FakeTorLab.LoggedInAsync(tor);
        await PhaseAsync(control, "PROGRESS=100");
    }

    /// <summary>Persian and Swedish have another minus, Turkish has another small I. Tor has none of that.</summary>
    [Theory]
    [InlineData("fa-IR")]
    [InlineData("sv-SE")]
    [InlineData("tr-TR")]
    public async Task Speaks_the_same_in_every_language(string language)
    {
        CultureInfo.CurrentCulture = new(language);
        var tor = _lab.Start(ReadyScripts.ClockWrong, "maxcircuitdirtiness 1.5 minutes");
        using var control = await FakeTorLab.LoggedInAsync(tor);
        Assert.Contains("WARNING=\"Clock skew -10800 in NETINFO cell from OR\"", await PhaseAsync(control, "WARN"), StringComparison.Ordinal);
        Assert.Equal("250 OK\r\n", await control.AskAsync("setevents circ signal notice"));
        Assert.Equal("250 OK\r\n", await control.AskAsync("signal shutdown"));
        Assert.Equal(0, await FakeTorLab.ExitCodeAsync(tor));
    }

    [Fact]
    public async Task A_bridge_that_does_not_answer_is_only_a_hint_at_first()
    {
        var tor = _lab.Start(ReadyScripts.StuckAt10.Then(new Problem("Connection timed out", "TIMEOUT", Count: 3, Serious: false)));
        using var control = await FakeTorLab.LoggedInAsync(tor);
        Assert.Contains("WARNING=\"Connection timed out\" REASON=TIMEOUT COUNT=3 RECOMMENDATION=ignore", await PhaseAsync(control, "WARN"), StringComparison.Ordinal);
        Assert.DoesNotContain(tor.LogLines, line => line.Contains("Problem bootstrapping", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_start_can_die()
    {
        var tor = _lab.Start(ReadyScripts.DiesDuringStart);
        Assert.Equal(1, await FakeTorLab.ExitCodeAsync(tor));
        Assert.EndsWith("Bootstrapped 10% (conn_done): Connected to a relay", tor.LogLines[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_connected_tor_can_die_later()
    {
        var tor = _lab.Start(_lab.Torrc(), ReadyScripts.DiesWhileConnected, _clock);
        using var control = await FakeTorLab.LoggedInAsync(tor);
        await PhaseAsync(control, "PROGRESS=100");
        Assert.False(tor.Exited.IsCompleted);
        Assert.Equal(1, await _clock.RunUntilAsync(tor.Exited));
        Assert.InRange(_clock.Passed, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60));
        Assert.Null(await control.ReadMessageAsync());
    }

    [Fact]
    public async Task A_slow_start_takes_its_time_and_still_works()
    {
        var tor = _lab.Start(_lab.Torrc(), ReadyScripts.SlowButGood, _clock);
        using var control = await FakeTorLab.LoggedInAsync(tor);
        await _clock.RunUntilAsync(PhaseAsync(control, "PROGRESS=100"));
        Assert.True(_clock.Passed >= TimeSpan.FromSeconds(15 * 7), $"Only {_clock.Passed}");
    }

    [Fact]
    public async Task Nothing_happens_before_the_network_is_switched_on()
    {
        var tor = _lab.Start(ReadyScripts.GoodDirectStart, "DisableNetwork 1");
        using var control = await FakeTorLab.LoggedInAsync(tor);
        Assert.Equal("", await control.InfoAsync("net/listeners/socks"));
        Assert.Equal("NOTICE BOOTSTRAP PROGRESS=0 TAG=starting SUMMARY=\"Starting\"", await control.InfoAsync("status/bootstrap-phase"));
        Assert.Equal("250 OK\r\n", await control.AskAsync("SETCONF DisableNetwork=0"));
        await PhaseAsync(control, "PROGRESS=100");
        Assert.Equal($"\"{tor.SocksPort}\"", await control.InfoAsync("net/listeners/socks"));
    }

    [Fact]
    public async Task A_script_comes_from_a_file_as_well()
    {
        const string Json = """
            {
              // Comments are fine.
              "version": "0.4.9.99",
              "steps": [
                { "do": "phase", "tag": "conn" },
                { "do": "pause", "time": "00:00:00.010" },
                { "do": "log", "level": "warn", "text": "Hello" },
                { "do": "phase", "tag": "loading_descriptors", "percent": 61 }
              ],
              "sites": [ { "host": "example.org", "port": 443, "server": "127.0.0.1:8080", "bytesPerSecond": 100 } ],
              "answers": [ { "command": "GETINFO version", "reply": "250 nonsense\r\n" } ]
            }
            """;
        var script = TorScript.FromJson(Json);
        Assert.Equal(new TorSite("example.org") { Port = 443, Server = new(IPAddress.Loopback, 8080), BytesPerSecond = 100 }, script.Sites.Single());
        var tor = _lab.Start(script);
        using var control = await FakeTorLab.LoggedInAsync(tor);
        Assert.Equal("NOTICE BOOTSTRAP PROGRESS=61 TAG=loading_descriptors SUMMARY=\"Loading relay descriptors\"", await PhaseAsync(control, "61"));
        Assert.Equal("250 nonsense\r\n", await control.AskAsync("GETINFO version"));
    }

    [Fact]
    public void Every_ready_script_survives_the_way_through_a_file() => Assert.All(
        ReadyScripts.ByName.Values,
        script => Assert.Equal(script.ToJson(), TorScript.FromJson(script.ToJson()).ToJson()));

    [Theory]
    [InlineData("""{ "stebs": [] }""")]
    [InlineData("""{ "steps": [ { "do": "phase", "tga": "conn" } ] }""")]
    [InlineData("""{ "steps": [ { "do": "pause" } ] }""")]
    [InlineData("""{ "steps": [ { "do": "fly" } ] }""")]
    public void A_mistake_in_a_script_file_is_not_ignored(string json) =>
        Assert.Throws<JsonException>(() => TorScript.FromJson(json));

    [Fact]
    public void A_script_never_leads_to_another_computer() => Assert.Throws<ArgumentException>(() =>
        _lab.Start(ReadyScripts.GoodDirectStart.Reaches("example.org", new(IPAddress.Parse("192.0.2.80"), 443))));

    [Fact]
    public void A_file_for_requests_needs_a_folder() => Assert.Throws<DirectoryNotFoundException>(() =>
        _lab.Start(new TorScript { RequestFile = Path.Combine(_lab.Folder, "missing", "requests.txt") }));

    /// <summary>A test must never wait in vain because FakeTor broke in the background. Here a site has a time that can not be.</summary>
    [Fact]
    public async Task A_mistake_inside_of_FakeTor_reaches_the_test_and_closes_the_ports()
    {
        var tor = FakeTorProcess.Start(_lab.Torrc(), ReadyScripts.GoodDirectStart.With(new TorSite("example.org") { Delay = TimeSpan.FromHours(-1) }));
        var port = tor.SocksPort;
        using (var app = await RawSocks.ConnectAsync(port))
        {
            await app.GreetAsync();
            await app.SendAsync([5, 1, 0, .. RawSocks.Target("example.org", 443)]);
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => tor.Exited.WaitAsync(FakeTorLab.Patience, TestContext.Current.CancellationToken));
        }
        await Assert.ThrowsAnyAsync<SocketException>(() => RawSocks.ConnectAsync(port));
    }

    /// <summary>Here the end is good at first, and only then a timer breaks while it is put away.</summary>
    [Fact]
    public async Task A_mistake_during_the_end_reaches_the_test_too()
    {
        var tor = FakeTorProcess.Start(_lab.Torrc(), ReadyScripts.GoodDirectStart, new BrokenClock());
        using var control = await FakeTorLab.ReadyAsync(tor);
        await control.AskAsync("SIGNAL SHUTDOWN");
        await Assert.ThrowsAsync<InvalidOperationException>(() => tor.Exited.WaitAsync(FakeTorLab.Patience, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void A_script_knows_only_the_phases_of_tor() =>
        Assert.Throws<ArgumentException>(() => _lab.Start(new TorScript().Then(new Phase("warp"))));

    public ValueTask DisposeAsync() => _lab.DisposeAsync();

    /// <summary>Waits for a message about the start with this text in it.</summary>
    private static async Task<string> PhaseAsync(RawControl control, string text)
    {
        await control.AskAsync("SETEVENTS STATUS_CLIENT");
        string now = await control.InfoAsync("status/bootstrap-phase");
        while (!now.Contains(text, StringComparison.Ordinal))
            now = (await control.EventWithAsync("BOOTSTRAP"))["650 STATUS_CLIENT ".Length..^2];
        return now;
    }

    private static int Percent(string line)
    {
        int at = line.IndexOf("Bootstrapped ", StringComparison.Ordinal) + "Bootstrapped ".Length;
        return int.Parse(line[at..line.IndexOf('%', at)], CultureInfo.InvariantCulture);
    }

    private sealed class BrokenClock : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) => new BrokenTimer();
    }

    private sealed class BrokenTimer : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period) => true;

        public void Dispose() => throw new InvalidOperationException("Broken.");

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
