using System.Text.Json;
using OnionHop.Core.Connecting;
using OnionHop.Tests.Bridges;
using static OnionHop.Core.Contracts;

namespace OnionHop.Tests.Cli;

public sealed class CommandLineTests : IAsyncDisposable
{
    /// <summary>What a crashed OnionHop has left goes away once, before the first connect.</summary>
    private static readonly string[] CleanUp = ["restore proxy", "proxy is as before"];

    private readonly CliBench _bench = new();

    public ValueTask DisposeAsync() => _bench.DisposeAsync();

    [Fact]
    public async Task Connect_stays_until_a_signal_and_undoes_everything_then_89()
    {
        var run = _bench.StartAsync("connect");
        await _bench.SeesAsync("Connected. Press Ctrl+C");
        Assert.False(run.IsCompleted);

        _bench.Stop();
        Assert.Equal(ExitCodes.Success, await run.InTimeAsync());
        Assert.Equal([.. CleanUp, "start Tor", "check traffic", "set proxy to 9050, SOCKS only", "restore proxy", "proxy is as before", "stop Tor", "Tor is gone", "close"], _bench.Calls.All);
        Assert.EndsWith("Disconnected.\n", _bench.Output, StringComparison.Ordinal);
        Assert.Empty(_bench.Errors);
    }

    /// <summary>A script sees by this that it never was connected.</summary>
    [Fact]
    public async Task A_signal_while_connecting_ends_with_130()
    {
        _bench.Engine.Script = session => session.Report(10);
        var run = _bench.StartAsync("connect");
        await _bench.SeesAsync("10 percent");
        _bench.Stop();
        Assert.Equal(ExitCodes.Stopped, await run.InTimeAsync());
        Assert.Equal([.. CleanUp, "start Tor", "stop Tor", "Tor is gone", "close"], _bench.Calls.All);
    }

    [Fact]
    public async Task A_failed_connect_ends_with_1_and_says_why()
    {
        _bench.Engine.OnStart = _ => throw new ReasonException(new Reason(ReasonCode.PortBusy, "9050"));
        Assert.Equal(ExitCodes.Failure, await _bench.RunAsync("connect"));
        Assert.Equal("Not connected. Another program uses the port. (9050)\n", _bench.Errors);
    }

    /// <summary>A service that ended here would leave its devices without Tor until somebody looks.</summary>
    [Fact]
    public async Task A_lost_connection_is_made_again_and_the_command_stays()
    {
        var run = _bench.StartAsync("connect");
        await _bench.SeesAsync("Connected. Press Ctrl+C");
        _bench.Engine.Session.Exit(ReasonCode.EngineStopped);
        await _bench.UntilAsync(() => _bench.Output.Split("Connected via direct").Length == 3, "connected again");
        Assert.False(run.IsCompleted);
        Assert.Equal("The connection was lost and is being made again. Tor ended by itself.\n", _bench.Errors);

        _bench.Stop();
        Assert.Equal(ExitCodes.Success, await run.InTimeAsync());
        Assert.Single(_bench.Calls.All, "set proxy to 9050, SOCKS only");
    }

    /// <summary>A service has to start again then.</summary>
    [Fact]
    public async Task A_connection_that_is_over_for_good_ends_with_1()
    {
        var run = _bench.StartAsync("connect");
        await _bench.SeesAsync("Connected. Press Ctrl+C");
        _bench.Engine.OnStart = _ => throw new ReasonException(new Reason(ReasonCode.EngineMissing));
        _bench.Engine.Session.Exit(ReasonCode.EngineStopped);
        Assert.Equal(ExitCodes.Failure, await run.InTimeAsync());
        Assert.EndsWith("Not connected. Tor is missing or cannot be put into its folder.\n", _bench.Errors, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_hold_it_only_tries_whether_it_connects()
    {
        Assert.Equal(ExitCodes.Success, await _bench.RunAsync("connect", "--hold", "off"));
        Assert.Contains("Connected via direct", _bench.Output, StringComparison.Ordinal);
        Assert.Contains("Tor exit IP: 192.0.2.7\n", _bench.Output, StringComparison.Ordinal);
        Assert.Contains("Tor is gone", _bench.Calls.All);
    }

    /// <summary>A script that only tries it wants to know where it comes out, and Tor tells that a moment later.</summary>
    [Fact]
    public async Task The_address_is_waited_for_before_the_end()
    {
        var gate = new TaskCompletionSource();
        var usual = _bench.Engine.Script;
        _bench.Engine.Script = session =>
        {
            // The first question belongs to the check.
            var questions = 0;
            session.OnReadRoute = cancel => ++questions == 1 ? Task.CompletedTask : gate.Task.WaitAsync(cancel);
            usual(session);
        };
        var run = _bench.StartAsync("connect", "--hold", "off");
        await _bench.SeesAsync("Connected via direct");
        Assert.DoesNotContain("Tor exit IP", _bench.Output, StringComparison.Ordinal);

        gate.SetResult();
        Assert.Equal(ExitCodes.Success, await run.InTimeAsync());
        Assert.Contains("Tor exit IP: 192.0.2.7\n", _bench.Output, StringComparison.Ordinal);
    }

    /// <summary>It gives no answer to that question, so nothing is worth waiting for, and any address would be a guess.</summary>
    [Fact]
    public async Task ArtiHop_says_once_that_nobody_knows_its_exit()
    {
        _bench.Route = RouteInfo.Unknown with { Knowledge = RouteKnowledge.EngineDoesNotTell };
        Assert.Equal(ExitCodes.Success, await _bench.TypeAsync("connect --engine artihop", "status", "json on", "status"));
        Assert.Equal([TorEngineKind.ArtiHop], _bench.Connection.EngineKinds);
        Assert.Equal(2, _bench.Output.Split("ArtiHop does not tell where it comes out").Length);
        Assert.Contains("  Public IP   : --\n", _bench.Output, StringComparison.Ordinal);
        Assert.Contains("\"connected\":true,\"status\":\"Connected\",\"ip\":\"--\"", _bench.Output, StringComparison.Ordinal);
    }

    /// <summary>The server of a router or a service in the background (#89). 3.13 stopped here.</summary>
    [Fact]
    public async Task Without_a_desktop_it_stays_connected_and_says_so_once_89()
    {
        _bench.Proxy.State = null;
        var run = _bench.StartAsync("connect");
        await _bench.SeesAsync("Connected. Press Ctrl+C");
        _bench.Engine.Session.Exit(ReasonCode.EngineStopped);
        await _bench.UntilAsync(() => _bench.Output.Split("Connected via direct").Length == 3, "connected again");
        Assert.False(run.IsCompleted);
        _bench.Stop();
        Assert.Equal(ExitCodes.Success, await run.InTimeAsync());
        Assert.StartsWith("There is no desktop here whose proxy could be set, so tell your programs where Tor is: SOCKS 127.0.0.1:9050", _bench.Errors, StringComparison.Ordinal);
        Assert.Equal(2, _bench.Errors.Split("There is no desktop here").Length);
    }

    /// <summary>The service of the README does not start again after 2 (3.13).</summary>
    [Theory]
    [InlineData("connect --mode vpn")]
    [InlineData("connect -mode tun")]
    [InlineData("connect --lan off --lan-interface wlan0")]
    [InlineData("conect")]
    [InlineData("--mode tun")]
    [InlineData("help nonsense")]
    [InlineData("exit-country")]
    [InlineData("exit-country Atlantis")]
    [InlineData("proxy")]
    [InlineData("proxy onn")]
    [InlineData("watch often")]
    [InlineData("json maybe")]
    public async Task A_typing_mistake_ends_with_2_and_touches_nothing(string words)
    {
        Assert.Equal(ExitCodes.WrongUsage, await _bench.RunAsync(words.Split(' ')));
        Assert.Empty(_bench.Calls.All);
        Assert.Empty(_bench.Output);
        Assert.NotEmpty(_bench.Errors);
    }

    /// <summary>3.13 answered as if nothing were connected, although a service held a connection.</summary>
    [Theory]
    [InlineData("status")]
    [InlineData("watch")]
    [InlineData("newnym")]
    [InlineData("exit-country de")]
    [InlineData("proxy off")]
    public async Task Nobody_pretends_to_know_the_connection_of_another_window(string words)
    {
        Assert.Equal(ExitCodes.Failure, await _bench.RunAsync(words.Split(' ')));
        Assert.Contains("cannot be reached", _bench.Errors, StringComparison.Ordinal);
        Assert.Empty(_bench.Output);
        Assert.Empty(_bench.Calls.All);
    }

    [Fact]
    public async Task What_is_not_there_yet_says_so()
    {
        Assert.Equal(ExitCodes.Failure, await _bench.RunAsync("plan", "--mode", "tun"));
        Assert.StartsWith("`plan` is not in this preview", _bench.Errors, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("version")]
    [InlineData("-v")]
    [InlineData("--VERSION")]
    public async Task The_version_names_the_build(string word)
    {
        Assert.Equal(ExitCodes.Success, await _bench.RunAsync(word));
        Assert.Equal("OnionHop CLI 3.99.0  (build 0123456789)\n", _bench.Output);
    }

    [Fact]
    public async Task Disconnect_cleans_up_after_a_crash()
    {
        Assert.Equal(ExitCodes.Success, await _bench.RunAsync("disconnect"));
        Assert.Equal(["clean up"], _bench.Calls.All);

        _bench.OnCleanUp = () => throw new IOException("The proxy cannot be written in /home/jane/x");
        Assert.Equal(ExitCodes.Failure, await _bench.RunAsync("disconnect"));
        Assert.Equal("It did not work: The proxy cannot be written in ~/x\n", _bench.Errors);

        // What a tunnel has left needs rights.
        _bench.OnCleanUp = () => Task.FromResult<Reason?>(new Reason(ReasonCode.NotUndone));
        Assert.Equal(ExitCodes.Failure, await _bench.RunAsync("disconnect"));
        Assert.EndsWith("The helper of OnionHop could not put everything back as it was.\n", _bench.Errors, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_prompt_works_from_a_script()
    {
        Assert.Equal(ExitCodes.Success, await _bench.TypeAsync(
            "", "nonsense", "newnym", "connect --smart off", "connect", "status", "newnym", "newnym", "json on", "status", "json off", "disconnect", "status", "quit", "connect"));

        Assert.DoesNotContain("onionhop>", _bench.Output, StringComparison.Ordinal);
        Assert.Equal(
            """
            Unknown command: nonsense. Type `help` for the list.
            There is no connection. Type connect first.
            There is a connection already. Type disconnect first.
            Tor takes a new route only every 10 seconds. Try it again in 10 s.
            json is on.
            json is off.

            """.ReplaceLineEndings("\n"),
            _bench.Errors);
        Assert.Contains("  Public IP   : 192.0.2.7 (NL)\n  SOCKS       : 127.0.0.1:9050\n", _bench.Output, StringComparison.Ordinal);
        Assert.Contains("""{"connected":true,"status":"Connected","ip":"192.0.2.7","socks":9050,"lan":false,"reason":null}""" + "\n", _bench.Output, StringComparison.Ordinal);
        Assert.Contains("Disconnected.\n  State       : Disconnected\n", _bench.Output, StringComparison.Ordinal);
        Assert.Single(_bench.Calls.All, "take a new route");
        Assert.Single(_bench.Calls.All, "start Tor");
    }

    [Fact]
    public async Task The_exit_country_changes_without_a_new_connection()
    {
        Assert.Equal(ExitCodes.Success, await _bench.TypeAsync("connect", "exit-country nl", "exit-country United\u00a0States", "exit-country \"United States\"", "exit-country Any"));
        Assert.Equal(
            ["change exit to Country { Code = NL }", "change exit to Country { Code = US }", "change exit to "],
            _bench.Calls.All.Where(call => call.StartsWith("change exit", StringComparison.Ordinal)));
        Assert.Contains("New connections leave Tor in NL.\n", _bench.Output, StringComparison.Ordinal);
        Assert.Contains("New connections leave Tor in any country.\n", _bench.Output, StringComparison.Ordinal);
        Assert.Equal("Usage: exit-country <country|auto>\n", _bench.Errors);
        Assert.Single(_bench.Calls.All, "start Tor");
    }

    [Fact]
    public async Task A_country_without_an_exit_changes_nothing()
    {
        var usual = _bench.Engine.Script;
        _bench.Engine.Script = session =>
        {
            session.AnswerToChangeOfExit = new Reason(ReasonCode.CountryHasNoExit);
            usual(session);
        };
        await _bench.TypeAsync("connect", "exit-country aq", "proxy off");
        Assert.Equal("Tor has no exit in this country right now. With auto instead of a country Tor chooses one.\n", _bench.Errors);

        // The refused country is forgotten, or the next change would ask for it again.
        Assert.Single(_bench.Calls.All, call => call.StartsWith("change exit", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_change_keeps_what_was_changed_before()
    {
        await _bench.TypeAsync("connect", "exit-country de", "proxy off", "proxy on");
        Assert.Equal(["change exit to Country { Code = DE }"], _bench.Calls.All.Where(call => call.StartsWith("change exit", StringComparison.Ordinal)));
    }

    /// <summary>Tor stays as it is, so downloads through its port go on.</summary>
    [Fact]
    public async Task The_proxy_of_the_system_can_be_cleared_and_set_while_connected()
    {
        Assert.Equal(ExitCodes.Success, await _bench.TypeAsync("connect --proxy-scope system", "proxy off", "status", "proxy on", "status"));
        Assert.Empty(_bench.Errors);
        Assert.Equal(
            [.. CleanUp, "set proxy to 9050", .. CleanUp, "set proxy to 9050", .. CleanUp],
            _bench.Calls.All.Where(call => call.Contains("proxy", StringComparison.Ordinal)));
        var (off, on) = (_bench.Output.IndexOf("  System proxy: off", StringComparison.Ordinal), _bench.Output.IndexOf("  System proxy: on", StringComparison.Ordinal));
        Assert.True(off >= 0 && on > off);
        Assert.Single(_bench.Calls.All, "start Tor");
    }

    [Fact]
    public async Task Without_a_desktop_there_is_no_proxy_to_set()
    {
        _bench.Proxy.State = null;
        await _bench.TypeAsync("connect", "proxy on");
        Assert.EndsWith("The proxy of the system is not changed.\n", _bench.Errors, StringComparison.Ordinal);
    }

    /// <summary>Nobody reads a last "disconnect" in a script that has none.</summary>
    [Fact]
    public async Task The_end_of_the_script_ends_the_connection()
    {
        Assert.Equal(ExitCodes.Success, await _bench.TypeAsync("connect"));
        Assert.Equal(["Tor is gone", "close"], _bench.Calls.All.TakeLast(2));
    }

    [Fact]
    public async Task A_signal_at_the_prompt_does_not_wait_for_a_line_89()
    {
        using var reader = new SilentReader();
        _bench.Input = reader;
        var run = _bench.StartAsync();
        await reader.Asked.InTimeAsync();
        _bench.Stop();
        Assert.Equal(ExitCodes.Success, await run.InTimeAsync());
    }

    [Fact]
    public async Task A_person_sees_whose_turn_it_is()
    {
        await using var bench = new CliBench { HasPerson = true };
        await bench.TypeAsync("connect", "quit");
        Assert.StartsWith("OnionHop CLI 3.99.0  (build 0123456789). Type help for the commands, or quit to leave.\nonionhop> ", bench.Output, StringComparison.Ordinal);
        Assert.Contains("onionhop [connected]> ", bench.Output, StringComparison.Ordinal);
    }

    /// <summary>A closed window or a full disk must not leave the proxy of the system behind.</summary>
    [Fact]
    public async Task A_missing_terminal_does_not_keep_it_from_cleaning_up()
    {
        using var broken = new BrokenWriter();
        await using var bench = new CliBench { BrokenOutput = broken };
        var run = bench.StartAsync("connect");
        await bench.UntilAsync(() => bench.Calls.All.Contains("set proxy to 9050, SOCKS only"), "the proxy is set");
        bench.Stop();
        await run.InTimeAsync();
        Assert.Contains("proxy is as before", bench.Calls.All);
        Assert.True(broken.Tries > 0);
    }

    [Fact]
    public async Task Json_has_one_object_for_each_change_and_nothing_else()
    {
        var run = _bench.StartAsync("connect", "--json");
        await _bench.SeesAsync("\"ip\":\"192.0.2.7\"");
        _bench.Stop();
        Assert.Equal(ExitCodes.Success, await run.InTimeAsync());

        var lines = _bench.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(
            ["Connecting...--", "Connected--", "Connected192.0.2.7", "Disconnecting...--", "Disconnected--"],
            lines.Select(line => JsonDocument.Parse(line).RootElement).Select(line => $"{line.GetProperty(JsonFields.Status)}{line.GetProperty(JsonFields.ExitAddress)}"));
        Assert.Equal(lines.Distinct(), lines);
    }

    /// <summary>A script reads the output line by line, whatever it types there.</summary>
    [Fact]
    public async Task Json_at_the_prompt_has_nothing_else_in_the_output_either()
    {
        Assert.Equal(ExitCodes.Success, await _bench.TypeAsync(
            "json on", "version", "help", "disconnect", "status", "connect", "newnym", "exit-country Germany", "proxy off", "status", "nonsense", "disconnect", "disconnect", "quit"));

        var lines = _bench.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.All(lines, line => Assert.Equal(JsonValueKind.Object, JsonDocument.Parse(line).RootElement.ValueKind));
        Assert.Contains("New connections leave Tor in DE.", _bench.Errors, StringComparison.Ordinal);
        Assert.Contains("There is no connection.", _bench.Errors, StringComparison.Ordinal);
        Assert.Contains("OnionHop CLI 3.99.0", _bench.Errors, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Json_can_be_switched_while_a_connection_stands()
    {
        await _bench.TypeAsync("connect", "json on", "disconnect", "connect --json off", "json on", "connect", "disconnect", "json off", "connect --json", "disconnect");
        var words = _bench.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.StartsWith('{') ? JsonDocument.Parse(line).RootElement.GetProperty(JsonFields.Status).GetString()! : line.Split(' ', '.', '/')[0]).ToList();
        // The address follows the first data: a line of its own as text, and once more "Connected" as JSON.
        string[] asText = ["Preparing", "Looking", "[1", "", "Checking", "Connected", "Tor"], asJson = ["Connecting...", "Connected", "Connected"], end = ["Disconnecting...", "Disconnected"];
        Assert.Equal([.. asText, .. end, .. asText, .. end, .. asJson, .. end], words);
    }

    [Fact]
    public async Task After_a_failed_connect_the_next_one_works()
    {
        var starts = 0;
        _bench.Engine.OnStart = _ => ++starts == 1 ? throw new ReasonException(new Reason(ReasonCode.PortBusy)) : Task.CompletedTask;
        await _bench.TypeAsync("connect", "connect", "connect");
        Assert.Equal("Not connected. Another program uses the port.\nThere is a connection already. Type disconnect first.\n", _bench.Errors);
        Assert.Equal(2, starts);
    }


    /// <summary>--proxy-scope local was the promise to leave the system alone.</summary>
    [Fact]
    public async Task A_connection_without_the_proxy_of_the_system_does_not_set_it_later()
    {
        await _bench.TypeAsync("connect --proxy-scope local", "proxy on");
        Assert.DoesNotContain(_bench.Calls.All, call => call.StartsWith("set proxy", StringComparison.Ordinal));
        Assert.Equal("This connection does not use the proxy of the system.\n", _bench.Errors);
    }

    /// <summary>Such as a time limit inside of a step. Nobody has asked for the end, so the prompt and the connection stay.</summary>
    [Fact]
    public async Task Something_that_gives_up_by_itself_does_not_end_the_prompt()
    {
        _bench.OnCleanUp = () => throw new TaskCanceledException();
        Assert.Equal(ExitCodes.Success, await _bench.TypeAsync("disconnect", "connect", "status"));
        Assert.StartsWith("It did not work: ", _bench.Errors, StringComparison.Ordinal);
        Assert.Contains("  State       : Connected\n", _bench.Output, StringComparison.Ordinal);
    }

    /// <summary>The errors of a service stand in the journal of the system, and people post them (#81).</summary>
    [Fact]
    public async Task The_details_of_a_problem_have_no_names_and_addresses_81()
    {
        _bench.Engine.OnStart = _ => throw new ReasonException(new Reason(ReasonCode.EngineMissing, $"/home/jane/.local/x: denied, {Sample.Obfs4()}"));
        Assert.Equal(ExitCodes.Failure, await _bench.RunAsync("connect"));
        Assert.Contains("Tor is missing or cannot be put into its folder. (/home/[hidden]/.local/x: denied, obfs4 [ip] [relay]", _bench.Errors, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Watch_writes_a_line_each_time_until_somebody_ends_it()
    {
        _bench.Input = new StringReader("json on\nconnect\nwatch 5\n");
        var run = _bench.StartAsync();
        for (var count = 3; count < 6; count++)
        {
            // Connect has written two, without the address and with it.
            await _bench.UntilAsync(() => _bench.Output.Split("\"connected\":true").Length - 1 >= count, $"line {count}");
            _bench.Time.Advance(TimeSpan.FromSeconds(4.9));
            Assert.Equal(count, _bench.Output.Split("\"connected\":true").Length - 1);
            _bench.Time.Advance(TimeSpan.FromSeconds(0.1));
        }

        _bench.Stop();
        Assert.Equal(ExitCodes.Success, await run.InTimeAsync());
    }

    /// <summary>"watch 0" would fill the disk of a service.</summary>
    [Fact]
    public async Task Watch_never_writes_more_often_than_once_a_second()
    {
        _bench.Input = new StringReader("json on\nwatch 0\n");
        var run = _bench.StartAsync();
        await _bench.SeesAsync("\"connected\":false");
        _bench.Time.Advance(TimeSpan.FromSeconds(0.9));
        Assert.Single(_bench.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        _bench.Stop();
        await run.InTimeAsync();
    }

    [Fact]
    public async Task What_is_saved_in_the_app_counts_here_too_89()
    {
        await File.WriteAllTextAsync(
            Path.Combine(_bench.Folder, SettingsFiles.Preferences), """{"proxy.scope":"local","proxy.socksPort":"9150","route.entryCountry":"NL"}""", TestContext.Current.CancellationToken);
        Assert.Equal(ExitCodes.Success, await _bench.RunAsync("connect", "--hold", "off"));
        Assert.DoesNotContain(_bench.Calls.All, call => call.StartsWith("set proxy", StringComparison.Ordinal));
        Assert.Contains("SOCKS 127.0.0.1:9150", _bench.Output, StringComparison.Ordinal);
        Assert.Equal("The country of the first relay (--entry) counts only without a bridge: with one, the bridge is the first relay.\n", _bench.Errors);
    }

    [Fact]
    public async Task What_does_not_count_is_said_and_does_not_stop_the_connect()
    {
        await File.WriteAllTextAsync(Path.Combine(_bench.Folder, SettingsFiles.Preferences), "{ nonsense", TestContext.Current.CancellationToken);
        Assert.Equal(ExitCodes.Success, await _bench.TypeAsync("connect --hold off --engine arti --tun-stack mixed"));
        Assert.Equal(
            $"""
            --engine arti is not in this version. The classic Tor is used.
            --hold does not count here: the prompt keeps the connection until you leave.
            Damaged, so an older copy or the default is used: {SettingsFiles.Preferences}
            --tun-stack counts only with --mode tun.

            """.ReplaceLineEndings("\n"),
            _bench.Errors);
        Assert.Contains("Connected via direct", _bench.Output, StringComparison.Ordinal);
    }

    /// <summary>With the defaults instead, Tor could be tried directly where that is dangerous.</summary>
    [Fact]
    public async Task Settings_that_cannot_be_read_stop_the_connect()
    {
        await using var held = new FileStream(Path.Combine(_bench.Folder, SettingsFiles.Preferences), FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        var run = _bench.StartAsync("connect", "--hold", "off");
        while (!run.IsCompleted) _bench.Time.Advance(TimeSpan.FromMilliseconds(100)); // It waits for a while, in case another program saves.
        Assert.Equal(ExitCodes.Failure, await run.InTimeAsync());
        Assert.Contains($"cannot be read right now ({SettingsFiles.Preferences})", _bench.Errors, StringComparison.Ordinal);
        Assert.Empty(_bench.Calls.All);
    }

    [Fact]
    public async Task A_wrong_adapter_names_the_right_ones_89()
    {
        Assert.Equal(ExitCodes.Failure, await _bench.RunAsync("connect", "--lan-interface", "eth7"));
        Assert.Contains("  This computer has wlan0 with 192.168.4.1\n", _bench.Errors, StringComparison.Ordinal);
        Assert.Empty(_bench.Calls.All);
    }

    /// <summary>It must never connect with less than was asked for, and ask nobody for rights.</summary>
    [Fact]
    public async Task What_this_version_cannot_do_is_said_before_anything_starts()
    {
        _bench.Connection.NoTunnel = new Reason(ReasonCode.NotInThisVersion, "The tunnel");
        Assert.Equal(ExitCodes.Failure, await _bench.RunAsync("connect", "--mode", "tun"));
        Assert.EndsWith("This preview of OnionHop 4 cannot do that yet. (The tunnel) Nothing was connected.\n", _bench.Errors, StringComparison.Ordinal);
        Assert.Empty(_bench.Output);
        Assert.Equal(["close"], _bench.Calls.All);
    }

    /// <summary>Its lines are cleaned already, see EverySourceTests.</summary>
    [Fact]
    public async Task The_log_is_only_shown_on_request()
    {
        using var reader = new SilentReader("connect", "logs on", "logs off");
        _bench.Input = reader;
        var run = _bench.StartAsync();
        await reader.Asked.InTimeAsync();
        _bench.Log("now off");

        reader.Type("logs on");
        await _bench.SeesAsync("logs is on.\nlogs is off.\nlogs is on.");
        _bench.Log("Tor: now on");
        await _bench.SeesAsync("Tor: now on");
        _bench.Stop();
        await run.InTimeAsync();
        Assert.DoesNotContain("now off", _bench.Errors, StringComparison.Ordinal);
    }

    /// <summary>A service or a script has to hear it, because browsers go on asking a proxy that is gone.</summary>
    [Fact]
    public async Task If_the_old_proxy_cannot_be_put_back_it_ends_with_1_and_says_so()
    {
        _bench.Proxy.OnRestore = () => throw new IOException("no");
        Assert.Equal(ExitCodes.Failure, await _bench.RunAsync("connect", "--hold", "off"));
        Assert.EndsWith("To try it again, start OnionHop once more and type disconnect.\n", _bench.Errors, StringComparison.Ordinal);
    }

    /// <summary>Whoever has stopped it knows that, and a script must not take it for something that went wrong by itself.</summary>
    [Fact]
    public async Task If_it_was_stopped_before_it_was_connected_it_stays_130()
    {
        _bench.Proxy.OnRestore = () => throw new IOException("no");
        _bench.Engine.Script = session => session.Report(5);
        var run = _bench.StartAsync("connect");
        await _bench.SeesAsync("5 percent");
        _bench.Stop();
        Assert.Equal(ExitCodes.Stopped, await run.InTimeAsync());
        Assert.Contains("could not be put back", _bench.Errors, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_end_of_hold_gives_1_too_if_the_old_proxy_cannot_be_put_back()
    {
        var run = _bench.StartAsync("connect");
        await _bench.SeesAsync("Connected. Press Ctrl+C");
        _bench.Proxy.OnRestore = () => throw new IOException("no");
        _bench.Stop();
        Assert.Equal(ExitCodes.Failure, await run.InTimeAsync());
    }

    [Fact]
    public async Task Disconnect_at_the_prompt_can_be_tried_again_until_the_old_proxy_is_back()
    {
        var tries = 0;
        _bench.Proxy.OnRestore = () => _bench.Proxy.State?.Socks is not null && ++tries < 4 ? throw new IOException("no") : Task.CompletedTask;
        Assert.Equal(ExitCodes.Success, await _bench.TypeAsync("connect", "disconnect", "disconnect", "disconnect", "disconnect"));
        Assert.Equal(string.Concat(Enumerable.Repeat("The proxy of the system could not be put back, so your browser may have no connection. Type disconnect to try it again.\n", 2)), _bench.Errors);
        Assert.EndsWith("There is no connection.\nThere is no connection.\n", _bench.Output, StringComparison.Ordinal);
        Assert.Equal(4, tries);
    }

    private sealed class BrokenWriter : StringWriter
    {
        public int Tries { get; private set; }

        public override void Write(string? value)
        {
            Tries++;
            throw new IOException("The terminal is gone.");
        }
    }
}
