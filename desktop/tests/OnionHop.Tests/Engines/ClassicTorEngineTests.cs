using System.Net;
using System.Net.Sockets;
using FakeTor.Scripts;
using OnionHop.Core.Connecting;
using OnionHop.Core.Engines;
using OnionHop.Core.Runtime;
using OnionHop.Tests.FakeTorTests;

namespace OnionHop.Tests.Engines;

/// <summary>How Tor starts and why it does not.</summary>
public sealed class ClassicTorEngineTests : IAsyncLifetime
{
    private const string IsMissing = Complaint + "PT_MISSING COUNT=2\r\n";
    private const string Complaint = "650 STATUS_CLIENT WARN BOOTSTRAP PROGRESS=50 TAG=loading_descriptors SUMMARY=\"x\" WARNING=\"x\" REASON=";

    private static readonly TorScript WithTransport = ReadyScripts.GoodBridgeStart with { StartsTransports = true };

    private readonly EngineBench _bench = new();

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => _bench.DisposeAsync();

    [Fact]
    public async Task Tor_connects_and_carries_an_app()
    {
        await using var server = new LocalServer();
        await _bench.ConnectedAsync(ReadyScripts.GoodDirectStart.Reaches("example.org", server.EndPoint));
        Assert.Equal(0, await _bench.AskAsync("example.org"));
        await SaysItIsDoneAsync();
    }

    /// <summary>From a folder with a blank and foreign letters, as every test here, and through the program that has to do it (#51, #88).</summary>
    [Fact]
    public async Task WebTunnel_goes_through_lyrebird_from_a_folder_with_a_blank_51_88()
    {
        var session = await _bench.ConnectedAsync(WithTransport, Starts.Direct(_bench.Port).With(Starts.WebTunnel));
        await EngineBench.UntilAsync(() => _bench.Running() == 2);
        await session.DisposeAsync();
        await EngineBench.UntilAsync(() => _bench.Running() == 0);
        Assert.DoesNotContain(_bench.Log, line => line.Contains("anaged proxy", StringComparison.Ordinal));
    }

    /// <summary>Tor ends its bridge program with the network and starts it again. That is no failure (measured).</summary>
    [Fact]
    public async Task Bridges_go_on_after_the_tunnel_was_started_again()
    {
        await using var server = new LocalServer();
        var session = await _bench.ConnectedAsync(WithTransport.Reaches("example.org", server.EndPoint), Starts.Direct(_bench.Port).With(Starts.Obfs4));
        await EngineBench.UntilAsync(() => _bench.Running() == 2);
        Assert.Null(await session.SetNetworkAsync(enabled: false, Cancel));
        await EngineBench.UntilAsync(() => _bench.Log.Any(line => line.Contains("Managed proxy \"N/A\"", StringComparison.Ordinal)));
        Assert.Null(await session.SetNetworkAsync(enabled: true, Cancel));
        await EngineBench.UntilAsync(() => _bench.Running() == 2);
        Assert.Equal(0, await _bench.AskAsync("example.org"));
        await session.DisposeAsync();
        Assert.Equal(new Reason(ReasonCode.EngineStopped, "OnionHop has ended it"), await session.Exited);
    }

    [Fact]
    public async Task A_bridge_program_that_is_not_back_yet_does_not_end_Tor()
    {
        var session = await PausedAsync(whilePaused: IsMissing, later: Complaint + "IOERROR COUNT=1\r\n" + IsMissing);
        await Assert.ThrowsAsync<TimeoutException>(() => session.Exited.WaitAsync(TimeSpan.FromSeconds(1), Cancel));
    }

    /// <summary>The pause excuses it only until Tor gets further.</summary>
    [Fact]
    public async Task A_bridge_program_that_is_missing_long_after_a_pause_ends_Tor()
    {
        var session = await PausedAsync(whilePaused: "", later: "650 STATUS_CLIENT NOTICE BOOTSTRAP PROGRESS=75 TAG=enough_dirinfo SUMMARY=\"x\"\r\n" + IsMissing);
        Assert.Equal(ReasonCode.TransportDidNotStart, (await session.Exited.WaitAsync(FakeTorLab.Patience, Cancel)).Code);
    }

    /// <summary>A Tor at 50 percent that was paused and goes on. NEWNYM only gives the script a moment to speak.</summary>
    private async Task<ITorSession> PausedAsync(string whilePaused, string later)
    {
        var script = new TorScript().Then(new Phase("loading_descriptors")).With(
            new ScriptedAnswer("SETCONF DisableNetwork=1", whilePaused + "250 OK\r\n"),
            new ScriptedAnswer("SIGNAL NEWNYM", "250 OK\r\n" + later));
        var session = await _bench.StartAsync(script, Starts.Direct(_bench.Port).With(Starts.Obfs4));
        await EngineBench.ReachesAsync(session, 50);
        Assert.Null(await session.SetNetworkAsync(enabled: false, Cancel));
        Assert.Null(await session.SetNetworkAsync(enabled: true, Cancel));
        Assert.Null(await session.TakeNewRouteAsync(Cancel));
        return session;
    }

    /// <summary>Everybody on the computer can read the arguments of a program.</summary>
    [Fact]
    public async Task No_secret_stands_in_the_arguments_or_the_log_81_98()
    {
        var start = Starts.Direct(_bench.Port).With(Starts.Obfs4, Starts.Snowflake) with { UpstreamProxy = new(UpstreamProxyKind.Socks5, "127.0.0.1", 1, "janedoe", "swordfish") };
        await _bench.ConnectedAsync(ReadyScripts.BridgeRefused.Then([.. ReadyScripts.GoodBridgeStart.Steps]), start);
        await SaysItIsDoneAsync();
        var log = string.Join('\n', _bench.Log);
        Assert.Contains("Proxy Client: unable to connect", log, StringComparison.Ordinal);
        foreach (var secret in new[] { "192.0.2.", "SECRETCERT", Starts.Print, "janedoe", "swordfish", "example.net", "Doe" })
        {
            Assert.DoesNotContain(secret, log, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task A_country_without_an_exit_is_found_before_Tor_starts()
    {
        Assert.Equal(ReasonCode.CountryHasNoExit, (await RefusedAsync(Starts.Direct(_bench.Port).Exit("aq"))).Code);
        Assert.Empty(_bench.Log);
    }

    [Fact]
    public async Task With_a_bridge_a_chosen_first_relay_is_refused_and_not_ignored()
    {
        var start = Starts.Direct(_bench.Port).With(Starts.Obfs4) with { Route = new RouteChoice(new RelayPin.Country("nl"), null) };
        Assert.Equal(ReasonCode.PinnedFirstRelayUnavailable, (await RefusedAsync(start)).Code);
    }

    [Fact]
    public async Task A_busy_port_is_named_before_Tor_starts()
    {
        using var other = new TcpListener(IPAddress.Loopback, _bench.Port);
        other.Start();
        var reason = await RefusedAsync(Starts.Direct(_bench.Port));
        Assert.Equal(ReasonCode.PortBusy, reason.Code);
        Assert.Contains($"{_bench.Port}", reason.Detail, StringComparison.Ordinal);
        Assert.Empty(_bench.Log);
    }

    /// <summary>Windows and macOS would open it, and then the apps of this computer would reach the other program.</summary>
    [Fact]
    public async Task A_port_that_is_busy_only_on_this_computer_cannot_be_shared()
    {
        using var other = new TcpListener(IPAddress.Loopback, _bench.Port);
        other.Start();
        Assert.Equal(ReasonCode.PortBusy, (await RefusedAsync(Starts.Direct(_bench.Port) with { Share = new LanShare(null) })).Code);
        Assert.Empty(_bench.Log);
    }

    /// <summary>In 3.x it looked shared and was not (#89).</summary>
    [Fact]
    public async Task An_address_that_is_gone_stops_the_connect_89()
    {
        var start = Starts.Direct(_bench.Port) with { Share = new LanShare(IPAddress.Parse("192.0.2.44")) };
        Assert.Equal(ReasonCode.ShareAddressGone, (await RefusedAsync(start)).Code);
    }

    [Fact]
    public async Task The_port_is_free_again_after_the_end_so_it_can_stay_the_same()
    {
        for (var i = 0; i < 2; i++) await (await _bench.ConnectedAsync(ReadyScripts.GoodDirectStart)).DisposeAsync();
    }

    [Fact]
    public async Task Without_Tor_the_reason_says_so()
    {
        File.Delete(Path.Combine(_bench.Folders.Tor, OperatingSystem.IsWindows() ? "tor.exe" : "tor"));
        Assert.Equal(ReasonCode.EngineMissing, (await RefusedAsync(Starts.Direct(_bench.Port))).Code);
    }

    [Fact]
    public async Task A_Tor_for_another_kind_of_computer_says_so()
    {
        await MakeUselessAsync(Path.Combine(_bench.Folders.Tor, OperatingSystem.IsWindows() ? "tor.exe" : "tor"));
        Assert.Equal(new Reason(ReasonCode.EngineMissing, "It is made for another kind of computer"), await RefusedAsync(Starts.Direct(_bench.Port)));
    }

    /// <summary>A kind without a program, such as Conjure or dnstt now, would keep Tor waiting without a word (#64).</summary>
    [Fact]
    public async Task A_kind_of_bridge_without_a_program_is_refused_64()
    {
        var bridge = new Core.Bridges.BridgeLine(Core.Bridges.Transport.Dnstt, "192.0.2.5", 80, Starts.Print, [new("domain", "t.example.org")]);
        var reason = await RefusedAsync(Starts.Direct(_bench.Port).With(bridge));
        Assert.Equal(new Reason(ReasonCode.TransportDidNotStart, "There is no program for Dnstt"), reason);
    }

    [Fact]
    public async Task A_bridge_program_that_a_virus_scanner_took_is_named_74()
    {
        File.Delete(_bench.Transport);
        var reason = await RefusedAsync(Starts.Direct(_bench.Port).With(Starts.Obfs4));
        Assert.Equal(ReasonCode.TransportDidNotStart, reason.Code);
        Assert.Contains("gone", reason.Detail, StringComparison.Ordinal);
    }

    /// <summary>Tor itself says only that it failed (#74).</summary>
    [Fact]
    public async Task A_bridge_program_that_cannot_run_says_why_74()
    {
        await MakeUselessAsync(_bench.Transport);
        Assert.Equal(new Reason(ReasonCode.TransportDidNotStart, "It is made for another kind of computer"), await EndsWithoutTransportAsync());
        if (OperatingSystem.IsWindows()) return;

        File.SetUnixFileMode(_bench.Transport, UnixFileMode.UserRead);
        Assert.Equal(new Reason(ReasonCode.TransportDidNotStart, "There is no right to run it"), await EndsWithoutTransportAsync());
    }

    [Fact]
    public async Task A_start_that_is_canceled_leaves_nothing_behind()
    {
        // This Tor opens its control port but never answers there.
        var script = new TorScript().With(new ScriptedAnswer("AUTHENTICATE", ""));
        using var user = new CancellationTokenSource();
        var starting = _bench.StartAsync(script, cancel: user.Token);
        await EngineBench.UntilAsync(() => _bench.Log.Any(line => line.Contains("Opened Control listener", StringComparison.Ordinal)));
        await user.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => starting);
        await EngineBench.UntilAsync(() => _bench.Running() == 0);
    }

    [Theory]
    [InlineData("AUTHENTICATE", "515 Authentication failed: Password did not match HashedControlPassword\r\n", ReasonCode.ConfigRefused)]
    [InlineData("SETCONF DisableNetwork=0", "553 Unable to set option: Failed to bind one of the listener ports.\r\n", ReasonCode.PortBusy)]
    public async Task What_Tor_answers_during_the_start_is_the_reason(string command, string answer, ReasonCode code)
    {
        var error = await Assert.ThrowsAsync<ReasonException>(() => _bench.StartAsync(new TorScript().With(new ScriptedAnswer(command, answer))));
        Assert.Equal(code, error.Reason.Code);
        await EngineBench.UntilAsync(() => _bench.Running() == 0);
    }

    [Fact]
    public async Task The_reason_never_has_words_of_an_earlier_try()
    {
        Assert.Contains("first failure", (await DiesAsync(new LogLine(LogLevel.Err, "first failure"), new Crash(1))).Detail, StringComparison.Ordinal);
        Assert.Equal(new Reason(ReasonCode.EngineStopped, "It ended with code 2"), await DiesAsync(new Crash(2)));

        // It dies while the engine switches the network on, so the start fails or the session has just begun.
        async Task<Reason> DiesAsync(params ScriptStep[] steps)
        {
            try
            {
                var session = await _bench.StartAsync(new TorScript().Then(steps));
                return await session.Exited.WaitAsync(FakeTorLab.Patience, Cancel);
            }
            catch (ReasonException error)
            {
                return error.Reason;
            }
        }
    }

    /// <summary>Tor would stay at 0 percent for ever, and only its log says why.</summary>
    [Fact]
    public async Task Behind_a_proxy_bridges_work_and_a_proxy_that_cannot_carry_Snowflake_is_named_88()
    {
        var start = Starts.Direct(_bench.Port).Behind(UpstreamProxyKind.Socks5);
        var session = await _bench.ConnectedAsync(WithTransport, start.With(Starts.Obfs4));
        await EngineBench.UntilAsync(() => _bench.Running() == 2);
        Assert.Equal(ReasonCode.UpstreamProxyFailed, (await session.ChangeBridgesAsync([Starts.Snowflake], Cancel))!.Code);
        Assert.Null(await session.ChangeBridgesAsync([Starts.WebTunnel], Cancel));
        await session.DisposeAsync();

        session = await _bench.StartAsync(new TorScript { StartsTransports = true }, start.With(Starts.Snowflake));
        var reason = await session.Exited.WaitAsync(FakeTorLab.Patience, Cancel);
        Assert.Equal(ReasonCode.UpstreamProxyFailed, reason.Code);
        Assert.Contains("proxy test failure", reason.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// Any sign can be in a password. lyrebird refuses the whole proxy if one is not escaped for it, and then no bridge works.
    /// </summary>
    [Theory]
    [InlineData(UpstreamProxyKind.Socks5)]
    [InlineData(UpstreamProxyKind.Https)]
    public async Task Bridges_work_behind_a_proxy_with_any_password_88(UpstreamProxyKind kind)
    {
        var start = Starts.Direct(_bench.Port).With(Starts.Obfs4) with { UpstreamProxy = new(kind, "192.0.2.1", 1080, "Jane Doe", "a/b:c@d#e?f%\u00e4") };
        var session = await _bench.ConnectedAsync(WithTransport, start);
        await EngineBench.UntilAsync(() => _bench.Running() == 2);
        Assert.Equal(ReasonCode.UpstreamProxyFailed, (await session.ChangeBridgesAsync([Starts.Plain], Cancel))!.Code);
        Assert.False(session.Exited.IsCompleted);
    }

    /// <summary>Everybody can read the arguments (#81). The Tor of Linux brings its own libraries.</summary>
    [Theory]
    [InlineData(SystemKind.Windows, "tor.exe", "tor-data-4", null)]
    [InlineData(SystemKind.MacOS, "tor", "tor", null)]
    [InlineData(SystemKind.Linux, "tor", "tor", "tor")]
    public void Tor_is_started_without_anything_secret_and_without_the_settings_of_another_one_81(SystemKind system, string file, string workFolder, string? libraries)
    {
        var start = ClassicTorEngine.Describe(new EngineFolders("root"), "the torrc", system);
        Assert.Equal(Path.Combine("root", "tor", file), start.File);
        Assert.Equal(["-f", "-", "--defaults-torrc", "none"], start.Arguments);
        Assert.Equal("the torrc", start.Input);
        Assert.Equal(Path.Combine("root", workFolder), start.WorkFolder);
        Assert.Equal(libraries is null ? null : Path.Combine("root", libraries), start.Environment.GetValueOrDefault("LD_LIBRARY_PATH"));
    }

    /// <summary>A crash of OnionHop cannot be played here, but this is what Tor sees of it: the control connection closes (#87).</summary>
    [Fact]
    public async Task Tor_ends_with_its_control_connection_87()
    {
        var script = ReadyScripts.GoodDirectStart.With(new ScriptedAnswer("GETINFO traffic", "nonsense\r\n"));
        var session = await _bench.ConnectedAsync(script);
        Assert.Null(await session.ReadTrafficAsync(Cancel));
        Assert.Equal(ReasonCode.EngineStopped, (await session.Exited.WaitAsync(FakeTorLab.Patience, Cancel)).Code);
        await EngineBench.UntilAsync(() => _bench.Running() == 0);
        Assert.Contains(_bench.Log, line => line.Contains("Owning controller connection has closed", StringComparison.Ordinal));
    }

    /// <summary>What Tor prints comes on another way than its progress and can be a moment behind.</summary>
    private Task SaysItIsDoneAsync() => EngineBench.UntilAsync(() => _bench.Log.Any(line => line.EndsWith("Bootstrapped 100% (done): Done", StringComparison.Ordinal)));

    private async Task<Reason> EndsWithoutTransportAsync()
    {
        // As a real Tor: it says that the program failed and then that the bridge has none.
        var script = new TorScript { StartsTransports = true }.Then(new Phase("starting"), new Pause(TimeSpan.FromMilliseconds(100)), new Problem("Can't connect to bridge", "PT_MISSING"));
        var session = await _bench.StartAsync(script, Starts.Direct(_bench.Port).With(Starts.Obfs4));
        return await session.Exited.WaitAsync(FakeTorLab.Patience, Cancel);
    }

    private async Task<Reason> RefusedAsync(EngineStart start) =>
        (await Assert.ThrowsAsync<ReasonException>(() => _bench.StartAsync(ReadyScripts.GoodDirectStart, start))).Reason;

    /// <summary>A file that no system takes for a program.</summary>
    private static Task MakeUselessAsync(string file) => File.WriteAllBytesAsync(file, [0, 1, 2, 3, 4, 5, 6, 7], Cancel);
}
