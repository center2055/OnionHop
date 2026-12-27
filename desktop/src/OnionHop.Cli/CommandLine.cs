using System.Collections.Immutable;
using System.Globalization;
using OnionHop.Core;
using OnionHop.Core.Connecting;
using OnionHop.Core.Net;
using OnionHop.Core.Settings;
using OnionHop.Core.Storage;

namespace OnionHop.Cli;

/// <summary>Runs one command, or asks for one after the other. Whatever happens, the connection is undone at the end.</summary>
internal sealed class CommandLine(CommandLineParts parts)
{
    private const int Success = Contracts.ExitCodes.Success, Failure = Contracts.ExitCodes.Failure, WrongUsage = Contracts.ExitCodes.WrongUsage;

    /// <summary>
    /// 3.13 answered such a command as if nothing were connected, whatever another window or a service did. To say so is
    /// honest, until OnionHop can be asked from outside.
    /// </summary>
    private const string OnlyInPrompt =
        "This works only at the prompt that holds the connection. Start it with `" + Contracts.Programs.ShortName + "` and connect there. A connection in another window or in a service cannot be reached.";

    private readonly Terminal _terminal = parts.Terminal;

    // All of it is only there from the first connect on.
    private UserData? _data;
    private OpenConnection? _open;
    private Narrator? _narrator;

    private bool _isJson;
    private volatile bool _showsLog;

    private Snapshot Now => _open?.Service.Current ?? Snapshot.Off;

    /// <summary>Gives the exit code.</summary>
    public async Task<int> RunAsync(IReadOnlyList<string> arguments, CancellationToken stop)
    {
        try
        {
            if (arguments.Count > 0) return await ExecuteAsync([.. arguments], isPrompt: false, stop);
            await PromptAsync(stop);
            return Success;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            return Contracts.ExitCodes.Stopped;
        }
        finally
        {
            await CloseAsync();
        }
    }

    private async Task PromptAsync(CancellationToken stop)
    {
        if (_terminal.HasPerson) _terminal.Say($"{Title()}. Type help for the commands, or quit to leave.");
        while (!stop.IsCancellationRequested)
        {
            try
            {
                if (await _terminal.AskAsync(Now.State is ConnectionState.Connected ? "onionhop [connected]> " : "onionhop> ", stop) is not { } line) return;
                if (Command.Split(line) is not { IsEmpty: false } words) continue;
                if (Command.Find(words[0]) is { Name: "quit" }) return;
                await ExecuteAsync(words, isPrompt: true, stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
        }
    }

    private async Task<int> ExecuteAsync(ImmutableArray<string> words, bool isPrompt, CancellationToken stop)
    {
        if (Command.Find(words[0]) is not { } command)
        {
            _terminal.Warn($"Unknown command: {words[0]}. Type `help` for the list.");
            return WrongUsage;
        }

        if (command.ComesLater)
        {
            _terminal.Warn(HelpText.NotYet(command));
            return Failure;
        }

        var arguments = words.RemoveAt(0);
        try
        {
            return command.Name switch
            {
                "connect" => await ConnectAsync(arguments, isPrompt, stop),
                "disconnect" => await DisconnectAsync(stop),
                "status" => isPrompt ? Status() : Refuse(OnlyInPrompt),
                "watch" => await WatchAsync(arguments, isPrompt, stop),
                "newnym" => await ChangeAsync(isPrompt, "New connections take another route now.", open => open.TakeNewRoute(stop)),
                "exit-country" => await ChangeExitAsync(command, arguments, isPrompt, stop),
                "proxy" => await SetProxyAsync(command, arguments, isPrompt, stop),
                "json" => Switch(command, arguments, _isJson, on => _isJson = on),
                "logs" => Switch(command, arguments, _showsLog, on => _showsLog = on),
                "version" => Version(),
                "help" => Help(arguments),
                _ => Success, // quit
            };
        }
        catch (Exception error) when (error is not OperationCanceledException || !stop.IsCancellationRequested)
        {
            // Also so that the prompt goes on.
            return Refuse(error switch
            {
                ReasonException { Reason: var reason } => Sentences.Of(reason),
                NotSupportedException => "This kind of connection is not in this preview of OnionHop 4 yet. Nothing was connected.",
                _ => $"It did not work: {parts.Redactor.Clean(error.Message)}",
            });
        }
    }

    private async Task<int> ConnectAsync(ImmutableArray<string> words, bool isPrompt, CancellationToken stop)
    {
        var options = ConnectOptions.Read(words, ConnectOptions.All);
        if (options.Problem is { } mistake) return Refuse($"{mistake} Nothing was connected.", WrongUsage);
        foreach (var warning in options.Warnings) _terminal.Warn(warning);
        if (options.Given.TryGetValue("json", out var json)) _isJson = json == Option.On;
        var holds = options.Given.GetValueOrDefault("hold") != Option.Off;
        if (isPrompt && options.Given.ContainsKey("hold")) _terminal.Warn("--hold does not count here: the prompt keeps the connection until you leave.");

        if (Now.State is not (ConnectionState.Off or ConnectionState.Failed)) return Refuse("There is a connection already. Type disconnect first.");

        _data ??= await OpenDataAsync();
        if (!_data.ClosedFiles.IsEmpty)
        {
            return Refuse($"Your settings cannot be read right now ({string.Join(", ", _data.ClosedFiles)}), so OnionHop does not know what you have chosen. Nothing was connected.");
        }

        var asked = AskedSettings.Over(_data.Settings.Current, options.Given);
        if (asked.Problem is { } problem) return Refuse($"{problem} Nothing was connected.", WrongUsage);
        foreach (var note in asked.Notes) _terminal.Warn(note);
        if (Settle(asked.Settings, _data) is not { } request) return Failure;

        stop.ThrowIfCancellationRequested();
        _open ??= await parts.Open(Log, stop);
        _narrator ??= new Narrator(_open.Service, _terminal);
        _narrator.IsJson = _isJson;
        return await HoldAsync(_open.Service, _narrator, request, holds && !isPrompt, stop);
    }

    private async Task<int> HoldAsync(ConnectionService service, Narrator narrator, ConnectionRequest request, bool holds, CancellationToken stop)
    {
        var before = service.Current.Version;
        await service.ConnectAsync(request);
        Snapshot result;
        try
        {
            result = await narrator.UntilAsync(before, state => state is ConnectionState.Connected or ConnectionState.Failed or ConnectionState.Off, stop);
        }
        catch (OperationCanceledException)
        {
            return Contracts.ExitCodes.Stopped;
        }

        if (result.State is not ConnectionState.Connected) return Failure;
        if (!holds) return Success;

        if (!_isJson) _terminal.Say($"Connected. Press Ctrl+C{(OperatingSystem.IsWindows() ? "" : " (or send SIGTERM)")} to disconnect and exit.");
        try
        {
            await narrator.UntilAsync(result.Version, state => state is ConnectionState.Failed or ConnectionState.Off, stop);

            // Nobody has asked for that end, so a service starts it again.
            return Failure;
        }
        catch (OperationCanceledException)
        {
            return Success;
        }
    }

    private async Task<UserData> OpenDataAsync()
    {
        var data = await parts.OpenData();
        if (!data.DamagedFiles.IsEmpty) _terminal.Warn($"Damaged, so an older copy or the default is used: {string.Join(", ", data.DamagedFiles)}");
        return data;
    }

    /// <summary>Null: it cannot work, and that has been said.</summary>
    private ConnectionRequest? Settle(AppSettings settings, UserData data)
    {
        try
        {
            var settled = RequestFrom.Settings(settings, data.Bridges.Current, parts.Cards);
            foreach (var unused in settled.Unused) _terminal.Warn(Sentences.Of(unused));
            return settled.Request;
        }
        catch (ReasonException error)
        {
            _terminal.Warn($"{Sentences.Of(error.Reason)} Nothing was connected.");
            if (error.Reason.Code == ReasonCode.ShareAddressGone)
            {
                foreach (var (card, address) in LanAddressFinder.Find(parts.Cards())) _terminal.Warn($"  This computer has {card} with {address}");
            }

            return null;
        }
    }

    private async Task<int> DisconnectAsync(CancellationToken stop)
    {
        if (_open is null)
        {
            await parts.CleanUp();
            Tell("What a crashed OnionHop may have left in the settings of the system is gone. A connection in another window or in a service has to be ended there.");
            return Success;
        }

        var wasOff = Now.State is ConnectionState.Off;
        await _open.Service.DisconnectAsync();
        await _narrator!.UntilAsync(Now.Version - 1, _ => true, stop);
        if (wasOff) Tell("There is no connection.");
        return Success;
    }

    private int Status()
    {
        if (_isJson)
        {
            _terminal.Say(JsonReport.Line(Now));
        }
        else
        {
            foreach (var line in TextReport.Dashboard(Now, parts.Time.GetUtcNow())) _terminal.Say(line);
        }

        return Success;
    }

    private async Task<int> WatchAsync(ImmutableArray<string> arguments, bool isPrompt, CancellationToken stop)
    {
        var seconds = 2;
        if (!arguments.IsEmpty && !int.TryParse(arguments[0], NumberStyles.None, CultureInfo.InvariantCulture, out seconds)) return Refuse("Usage: watch [seconds]", WrongUsage);
        if (!isPrompt) return Refuse(OnlyInPrompt);

        seconds = Math.Clamp(seconds, 1, 60);
        if (!_isJson) _terminal.Say($"Every {seconds} s, until you press Ctrl+C.");
        while (true)
        {
            _terminal.Say(_isJson ? JsonReport.Line(Now) : TextReport.Short(Now));
            await Task.Delay(TimeSpan.FromSeconds(seconds), parts.Time, stop);
        }
    }

    private Task<int> ChangeExitAsync(Command command, ImmutableArray<string> arguments, bool isPrompt, CancellationToken stop)
    {
        var country = arguments.IsEmpty ? null : ConnectOptions.All.First(option => option.Name == "exit").Read(arguments[0]);
        if (country is null) return Task.FromResult(WrongUse(command));
        var isAny = country == "auto";
        return ChangeAsync(
            isPrompt,
            isAny ? "New connections leave Tor in any country." : $"New connections leave Tor in {country}.",
            open => open.ChangeExitCountry(isAny ? null : country, stop));
    }

    private async Task<int> SetProxyAsync(Command command, ImmutableArray<string> arguments, bool isPrompt, CancellationToken stop)
    {
        if (arguments.IsEmpty || Option.ReadSwitch(arguments[0]) is not { } word) return WrongUse(command);
        if (Now is { State: ConnectionState.Connected, Coverage: not Coverage.Browser }) return Refuse("This connection does not use the proxy of the system.");
        return await ChangeAsync(isPrompt, $"The proxy of the system is {word}.", open => open.SetSystemProxy(word == Option.On, stop));
    }

    /// <summary>Changes something in the connection that stands.</summary>
    private async Task<int> ChangeAsync(bool isPrompt, string done, Func<OpenConnection, Task<Reason?>> change)
    {
        if (!isPrompt) return Refuse(OnlyInPrompt);
        if (_open is null || Now.State is not ConnectionState.Connected) return Refuse("There is no connection. Type connect first.");
        if (await change(_open) is { } problem) return Refuse(Sentences.Of(problem));
        Tell(done);
        return Success;
    }

    private int Switch(Command command, ImmutableArray<string> arguments, bool isOn, Action<bool> set)
    {
        if ((arguments.IsEmpty ? isOn ? Option.Off : Option.On : Option.ReadSwitch(arguments[0])) is not { } word) return WrongUse(command);
        set(word == Option.On);
        if (_narrator is not null) _narrator.IsJson = _isJson;

        // Not to the output: a script that has just asked for JSON reads nothing else there.
        _terminal.Warn($"{command.Name} is {word}.");
        return Success;
    }

    private int Version()
    {
        Tell(Title());
        return Success;
    }

    /// <summary>With the build, because two of them can have the same number.</summary>
    private string Title()
    {
        var version = parts.Version.Split('+', 2);
        return $"OnionHop CLI {version[0]}  (build {(version is [_, { Length: > 0 } build] ? build[..Math.Min(build.Length, 10)] : "local")})";
    }

    private int Help(ImmutableArray<string> arguments)
    {
        if ((arguments.IsEmpty ? HelpText.Overview() : HelpText.Of(arguments[0])) is not { } lines) return Refuse($"There is no command {arguments[0]}. Type `help` for the list.", WrongUsage);
        foreach (var line in lines) Tell(line);
        return Success;
    }

    private int WrongUse(Command command) => Refuse($"Usage: {command.Name} {command.Arguments}", WrongUsage);

    /// <summary>For people. A script that has asked for JSON finds nothing else in the output.</summary>
    private void Tell(string line)
    {
        if (_isJson) _terminal.Warn(line);
        else _terminal.Say(line);
    }

    private int Refuse(string why, int code = Failure)
    {
        _terminal.Warn(why);
        return code;
    }

    private void Log(string line)
    {
        if (!_showsLog) return;
        line = parts.Redactor.Clean(line);
        if (_narrator is null) _terminal.Warn(line);
        else _narrator.Log(line);
    }

    private async Task CloseAsync()
    {
        // The connection comes first and the console last, because the console can stand still.
        if (_open is not null)
        {
            await _open.Service.DisposeAsync();
            _open.Close();
        }

        if (_narrator is not null) await _narrator.DisposeAsync();
        if (_data is not null) await _data.DisposeAsync();
        if (Now.CleanUpNeeded) _terminal.Warn($"Something in the settings of the system could not be put back. `{Contracts.Programs.ShortName} disconnect` tries it again.");
    }
}
