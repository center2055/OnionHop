using System.Collections.Immutable;
using System.Globalization;
using OnionHop.Core;
using OnionHop.Core.Bridges.Supply;
using OnionHop.Core.Connecting;
using OnionHop.Core.Net;
using OnionHop.Core.Settings;
using OnionHop.Core.Storage;
using OnionHop.Tunnel;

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
        "This works only at the prompt that holds the connection: start OnionHop without a command and connect there. A connection in another window or in a service cannot be reached.";

    /// <summary>How long a command waits to see what has come of it. The connection does not depend on that.</summary>
    private static readonly TimeSpan TimeToSee = TimeSpan.FromSeconds(10);

    private readonly Terminal _terminal = parts.Terminal;

    // All of it is only there from the first command on that needs it.
    private UserData? _data;
    private OpenConnection? _open;
    private Narrator? _narrator;

    /// <summary>What was asked for, and what of it counts by now.</summary>
    private ConnectionRequest? _asked, _wanted;

    private bool _isJson;
    private volatile bool _showsLog;

    private Snapshot Now => _open?.Service.Current ?? Snapshot.Off;

    /// <summary>Gives the exit code.</summary>
    public async Task<int> RunAsync(IReadOnlyList<string> arguments, CancellationToken stop)
    {
        var (code, leavesBlock) = (Success, false);
        try
        {
            if (arguments.Count > 0) code = await ExecuteAsync([.. arguments], isPrompt: false, stop);
            else await PromptAsync(stop);

            // Whoever stops this or leaves the prompt wants the internet back. Here the connection has ended by itself.
            leavesBlock = arguments.Count > 0 && Now is { State: ConnectionState.Failed, HasBlock: true } && !stop.IsCancellationRequested;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            code = Contracts.ExitCodes.Stopped;
        }
        finally
        {
            await CloseAsync(leavesBlock);
        }

        // A script or a service has to hear that programs may still be sent to a Tor that is gone.
        return code == Success && Now.CleanUpNeeded ? Failure : code;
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
                "newnym" => await TakeNewRouteAsync(isPrompt, stop),
                "exit-country" => await ChangeExitAsync(command, arguments, isPrompt, stop),
                "proxy" => await SetProxyAsync(command, arguments, isPrompt, stop),
                "update-bridges" => await UpdateBridgesAsync(stop),
                "scan" => await ScanAsync(command, arguments, stop),
                "tor-only" => await SwitchTorOnlyAsync(command, arguments, stop),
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

        if (await OpenDataAsync() is not { } data) return Refuse("Nothing was connected.");
        var asked = AskedSettings.Over(data.Settings.Current, options.Given);
        if (asked.Problem is { } problem) return Refuse($"{problem} Nothing was connected.", WrongUsage);
        foreach (var note in asked.Notes) _terminal.Warn(note);
        if (Settle(asked.Settings, data) is not { } request) return Failure;

        stop.ThrowIfCancellationRequested();
        var service = Open(data).Service;
        if (service.WhyNot(request) is { } missing) return Refuse($"{Sentences.Of(missing)} Nothing was connected.");

        (_asked, _wanted) = (request, request);
        if (_narrator is null) await service.CleanUpAsync();
        _narrator ??= new Narrator(service, _terminal);
        _narrator.IsJson = _isJson;
        return await HoldAsync(service, _narrator, request, holds, isPrompt, stop);
    }

    private async Task<int> HoldAsync(ConnectionService service, Narrator narrator, ConnectionRequest request, bool holds, bool isPrompt, CancellationToken stop)
    {
        var before = service.Current.Version;
        await service.ConnectAsync(request);
        Snapshot result;
        try
        {
            result = await narrator.UntilAsync(before, shot => shot.State is ConnectionState.Connected || IsOver(shot), stop);
        }
        catch (OperationCanceledException)
        {
            return Contracts.ExitCodes.Stopped;
        }

        if (IsOver(result)) return Failure;
        foreach (var line in TunnelSentences.Of(request, result.Tunnel == TunnelCarrying.Yes, result.TorOnly != TorOnlyState.Off, result.ListsLeftOut)) Tell(line);
        if (!holds || isPrompt)
        {
            await SeeAddressAsync(stop);
            return Success;
        }

        if (!_isJson) _terminal.Say($"Connected. Press Ctrl+C{(OperatingSystem.IsWindows() ? "" : " (or send SIGTERM)")} to disconnect and exit.");
        try
        {
            // A connection that gets lost is made again. If that is over too, nobody has asked for it, so a service starts it again.
            await narrator.UntilAsync(result.Version, IsOver, stop);
            return Failure;
        }
        catch (OperationCanceledException)
        {
            return Success;
        }
    }

    /// <summary>Where it comes out is known right after the first data. The next line of a script can ask for it.</summary>
    private Task<Snapshot?> SeeAddressAsync(CancellationToken stop) =>
        SeeAsync(shot => shot is { State: not ConnectionState.Connected { Exit: null } } or { Route.Knowledge: RouteKnowledge.EngineDoesNotTell }, stop);

    /// <summary>What there is from now on. Null: it does not come in time.</summary>
    private async Task<Snapshot?> SeeAsync(Func<Snapshot, bool> isIt, CancellationToken stop)
    {
        using var late = new CancellationTokenSource(TimeToSee, parts.Time);
        using var over = CancellationTokenSource.CreateLinkedTokenSource(stop, late.Token);
        try
        {
            return await _narrator!.UntilAsync(Now.Version - 1, isIt, over.Token);
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            return null;
        }
    }

    private static bool IsOver(Snapshot shot) => shot.State is ConnectionState.Failed or ConnectionState.Off;

    /// <summary>Null: what the user has chosen cannot be read, and that has been said.</summary>
    private async Task<UserData?> OpenDataAsync()
    {
        var data = await OpenFilesAsync();
        if (data.ClosedFiles.IsEmpty) return data;
        _terminal.Warn($"Your settings cannot be read right now ({string.Join(", ", data.ClosedFiles)}), so OnionHop does not know what you have chosen.");
        return null;
    }

    private async Task<UserData> OpenFilesAsync()
    {
        if (_data is not null) return _data;
        _data = await parts.OpenData();
        if (!_data.DamagedFiles.IsEmpty) _terminal.Warn($"Damaged, so an older copy or the default is used: {string.Join(", ", _data.DamagedFiles)}");
        return _data;
    }

    private OpenConnection Open(UserData data) => _open ??= parts.Open(data, Log);

    private async Task<int> UpdateBridgesAsync(CancellationToken stop)
    {
        if (await OpenDataAsync() is not { } data) return Failure;
        var settings = data.Settings.Current;
        if (WebWay.ForBridges(Now, RequestFrom.ProxyOf(settings)) is not { } way)
        {
            return Refuse("The connection does not stand right now, and nothing is loaded past Tor meanwhile. Try it again when it stands, or type disconnect first.");
        }

        if (way is not WebWay.ThroughTor) _terminal.Warn("There is no connection here, so your provider can see that lists of bridges are loaded.");
        var open = Open(data);
        switch (await open.Supply.LoadNewListsAsync(way, open.Service.CountryOf(settings.Get(SettingsRegistry.BridgeCountry)), stop))
        {
            case LoadResult.Loaded:
                Tell("New lists of bridges are here. The next connect uses them.");
                return Success;
            case LoadResult.UpToDate:
                Tell("The lists of bridges were loaded a moment ago. There are no newer ones.");
                return Success;
            default:
                return Refuse("No list of bridges came. What was there before still counts.");
        }
    }

    private async Task<int> ScanAsync(Command command, ImmutableArray<string> arguments, CancellationToken stop)
    {
        if (ScanOrder.Read(arguments) is not { } order) return WrongUse(command);
        if (order.IsJson) _isJson = true;
        if (order.IsGone) return Refuse($"OnionHop 4 does not use {order.Bridges}, so there is nothing to test.");
        if (Now.State is not (ConnectionState.Off or ConnectionState.Failed or ConnectionState.Connected)) return Refuse("The connection does not stand right now, and a test would disturb it. Try it again when it stands, or type disconnect first.");
        if (await OpenDataAsync() is not { } data) return Failure;
        if (!LanAddressFinder.HasNetwork(parts.Cards())) return Refuse(Sentences.Of(new Reason(ReasonCode.NoNetwork)));

        return await new BridgeScan(_terminal, data, parts.Time, _isJson).RunAsync(order, Open(data), stop);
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
        if (_narrator is null)
        {
            if (await parts.CleanUp() is { } problem) return Refuse(Sentences.OfCleanUp(problem));
            Tell("What an earlier OnionHop may have left in the settings of the system is gone, also its block. A connection in another window or in a service has to be ended there.");
            return Success;
        }

        var wasOff = Now.State is ConnectionState.Off;
        await _open!.Service.DisconnectAsync();

        // Once more, now with the rights that a tunnel needs. Only if something is left.
        var left = Now.CleanUpNeeded ? await _open.Service.RepairAsync() : null;
        await _narrator.UntilAsync(Now.Version - 1, _ => true, stop);
        if (left is not null) return Refuse(Now.RepairNeeded ? Sentences.Of(left) : $"{Sentences.OfLeftovers(Now)} {Sentences.TryAgainHere}");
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

    private async Task<int> TakeNewRouteAsync(bool isPrompt, CancellationToken stop)
    {
        if (WhyNoChange(isPrompt) is { } none) return Refuse(none);
        switch (await _open!.Service.NewRouteAsync().WaitAsync(stop))
        {
            case NewRouteResult.Taken:
                Tell("New connections take another route now.");
                await SeeAddressAsync(stop);
                return Success;
            case NewRouteResult.TooSoon { Wait: var wait }:
                return Refuse($"Tor takes a new route only every 10 seconds. Try it again in {Math.Ceiling(wait.TotalSeconds)} s.");
            case NewRouteResult.NotPossible { Why: { } why }:
                return Refuse(Sentences.Of(why));
            default:
                return Refuse("There is no new route right now.");
        }
    }

    private async Task<int> ChangeExitAsync(Command command, ImmutableArray<string> arguments, bool isPrompt, CancellationToken stop)
    {
        var country = arguments.IsEmpty ? null : ConnectOptions.All.First(option => option.Name == "exit").Read(arguments[0]);
        if (country is null) return WrongUse(command);
        if (WhyNoChange(isPrompt) is { } none) return Refuse(none);
        RelayPin? exit = country == "auto" ? null : new RelayPin.Country(country);
        if (await ApplyAsync(_wanted! with { Route = _wanted.Route with { Exit = exit } }, stop) is { } problem) return Refuse(Sentences.Of(problem));
        Tell(exit is null ? "New connections leave Tor in any country." : $"New connections leave Tor in {country}.");
        await SeeAddressAsync(stop);
        return Success;
    }

    private async Task<int> SetProxyAsync(Command command, ImmutableArray<string> arguments, bool isPrompt, CancellationToken stop)
    {
        if (arguments.IsEmpty || Option.ReadSwitch(arguments[0]) is not { } word) return WrongUse(command);
        if (WhyNoChange(isPrompt) is { } none) return Refuse(none);
        if (_asked!.Coverage is not Coverage.Browser) return Refuse("This connection does not use the proxy of the system.");

        var isOn = word == Option.On;
        if (await ApplyAsync(_wanted! with { Coverage = isOn ? _asked.Coverage : new Coverage.PortOnly() }, stop) is { } problem) return Refuse(Sentences.Of(problem));
        var now = await SeeAsync(shot => shot.SystemProxyOn == isOn || shot.Notices.HasFlag(ConnectionNotices.NoDesktop) || IsOver(shot), stop);
        if (now?.SystemProxyOn != isOn) return Refuse("The proxy of the system is not changed.");
        Tell($"The proxy of the system is {word}.");
        return Success;
    }

    /// <summary>Null: the connection can be changed.</summary>
    private string? WhyNoChange(bool isPrompt) =>
        !isPrompt ? OnlyInPrompt : Now.State is ConnectionState.Connected ? null : "There is no connection. Type connect first.";

    /// <summary>Changes the connection that stands. Null: it is taken.</summary>
    private async Task<Reason?> ApplyAsync(ConnectionRequest wanted, CancellationToken stop)
    {
        var problem = await _open!.Service.ApplyAsync(wanted).WaitAsync(stop);
        if (problem is null) _wanted = wanted;
        return problem;
    }

    /// <summary>With the words and the codes of 3.13, only that V4 asks for the rights by itself (#94).</summary>
    private async Task<int> SwitchTorOnlyAsync(Command command, ImmutableArray<string> arguments, CancellationToken stop)
    {
        if (parts.TorOnly() is not { } now) return Refuse("Tor-only mode works through Windows Firewall, so it is only available on Windows.");
        const string IsOff = "Tor-only mode is OFF.";
        switch (arguments.IsEmpty ? "status" : arguments[0].ToLowerInvariant())
        {
            case "status":
                Tell(now switch
                {
                    TorOnlyState.On => "Tor-only mode is ON: Windows Firewall lets only Tor's programs reach the internet, connected or not.",
                    TorOnlyState.Damaged => Sentences.TorOnlyDamaged,
                    _ => IsOff,
                });
                return Success;
            case Option.On:
                Tell("Turning Tor-only mode on (Windows Firewall)...");
                if (await SetAsync(isOn: true) is { } refused) return Refuse(Sentences.OfTorOnly(refused));
                Tell("Tor-only mode is ON: only Tor's programs can reach the internet, also while disconnected. Turn it off with `tor-only off`.");
                Tell(Sentences.NamesInTorOnly);
                return Success;
            case Option.Off:
                Tell("Turning Tor-only mode off...");
                if (now != TorOnlyState.Off && await SetAsync(isOn: false) is { } stays) return Refuse(Sentences.OfTorOnly(stays));
                Tell(IsOff);
                return Success;
            default:
                return WrongUse(command);
        }

        // It needs nothing of what the user has chosen, so files that cannot be read do not keep the mode on.
        async Task<Reason?> SetAsync(bool isOn) => await Open(await OpenFilesAsync()).Service.SetTorOnlyAsync(isOn, stop);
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
        if (_narrator is null) _terminal.Warn(line);
        else _narrator.Log(line);
    }

    private async Task CloseAsync(bool leavesBlock)
    {
        // The connection comes first and the console last, because the console can stand still.
        if (_open is not null)
        {
            await _open.Service.EndAsync(leavesBlock);
            await _open.CloseAsync();
        }

        if (_narrator is not null) await _narrator.DisposeAsync();
        if (_data is not null) await _data.DisposeAsync();
        if (Now.CleanUpNeeded && !leavesBlock) _terminal.Warn($"{Sentences.OfLeftovers(Now)} To try it again, start OnionHop once more and type disconnect.");
    }
}
