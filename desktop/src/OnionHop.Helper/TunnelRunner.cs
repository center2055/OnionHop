using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using OnionHop.Tunnel;
using OnionHop.Tunnel.SingBox;

namespace OnionHop.Helper;

/// <summary>
/// Starts the tunnel program, sees that names come from it, and starts it again when it ends by itself. One call after the
/// other: <see cref="HelperSession"/> takes care of that.
/// </summary>
internal sealed class TunnelRunner(
    SystemParts system,
    HelperFolder folder,
    CoreFolder core,
    CleanUp cleanUp,
    BlockKeeper blocks,
    TorOnlyKeeper torOnly,
    // Is called from several threads.
    Action<HelperEvent> say,
    // The state is another one.
    Action changed,
    // The tunnel program has ended by itself. Whoever hears it calls RestartAsync when it is its turn.
    Action<RunningTunnel> ended)
{
    public const int RestartsPerMinute = 3;

    /// <summary>Long, because a slow computer with a virus scanner takes its time. Until then the user sees that it starts.</summary>
    public static readonly TimeSpan StartLimit = TimeSpan.FromSeconds(60);

    /// <summary>For all tries of a restart together. The app waits a bit longer for its answers (TunnelHost.CommandLimit).</summary>
    public static readonly TimeSpan RestartLimit = TimeSpan.FromMinutes(2);

    private static readonly TimeSpan CheckLimit = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan StopLimit = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan LookUpLimit = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan PauseBetweenLookUps = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan PauseForOldAdapter = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan CountedFor = TimeSpan.FromMinutes(1);

    private const int TriesWithOldAdapter = 4;

    private readonly IComputer _computer = system.Computer;
    private readonly TimeProvider _time = system.Time;
    private readonly Queue<long> _restarts = new();
    private PreparedTunnel? _plan;
    private RunningTunnel? _running;
    private bool _torReady;

    public TunnelState State { get; private set; }

    /// <summary>
    /// Takes the new plan, also while a tunnel runs. Everything that can be wrong with it is found before that tunnel is
    /// touched. After a failure later on there is no tunnel. The block comes before all of it, and no failure takes it away.
    /// </summary>
    public async Task StartAsync(RoutingPlan plan, bool block, CancellationToken cancel)
    {
        if (PlanCheck.Check(plan) is { } wrong) throw new HelperException(HelperProblem.PlanRefused, $"The plan is refused: {wrong}.");
        if (_computer.WhyNoTunnel is { } missing) throw new HelperException(HelperProblem.TunnelDidNotStart, missing);
        core.Prepare();
        PreparedTunnel prepared;
        try
        {
            prepared = await PrepareAsync(plan, cancel).ConfigureAwait(false);
            if (block) await blocks.RaiseAsync(prepared, FinderFor(prepared), cancel).ConfigureAwait(false);
        }
        catch when (_plan is not null)
        {
            folder.DeleteTunnelFolders(except: _plan.Folder);
            throw;
        }
        catch
        {
            await StopAsync().ConfigureAwait(false);
            throw;
        }

        await EndProgramAsync().ConfigureAwait(false);
        try
        {
            _plan = prepared;
            _restarts.Clear();
            Enter(TunnelState.Starting);
            folder.DeleteTunnelFolders(except: prepared.Folder);
            await LaunchAsync(cancel).ConfigureAwait(false);
        }
        catch
        {
            await StopAsync().ConfigureAwait(false);
            throw;
        }

        core.RemoveOlderVersions();
    }

    /// <summary>If it does not come back, everything is undone.</summary>
    public async Task RestartAsync(RunningTunnel gone, CancellationToken cancel)
    {
        // A command that came first has already stopped it or put another one in its place.
        if (gone != _running) return;
        await EndProgramAsync().ConfigureAwait(false);
        _plan = _plan!.WithOtherAddresses();
        var isBack = false;
        try
        {
            isBack = await ComesBackAsync(cancel).ConfigureAwait(false);
        }
        finally
        {
            // Also after a cancel: the command that has ended this can be refused itself, and then nobody would start the
            // tunnel again.
            if (!isBack) await StopAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Also when none runs.</summary>
    /// <returns>What could not be undone.</returns>
    public async Task<IReadOnlyList<string>> StopAsync()
    {
        await EndProgramAsync().ConfigureAwait(false);
        _plan = null;
        _torReady = false;
        var left = await cleanUp.AfterTunnelAsync().ConfigureAwait(false);

        // Not everybody who stops has a command to answer.
        foreach (var change in left) say(new HelperEvent.NotUndone(change));
        Enter(TunnelState.Off);
        return left;
    }

    /// <summary>Whether other programs have left the rules beside the running tunnel alone. Without them it would carry nothing and still look fine.</summary>
    public void Look()
    {
        if (_running is not { } running || running.Process.Ended.IsCompleted) return;
        try
        {
            if (_computer.KeepRules(onlySomeApps: _plan!.Plan.Default == TrafficPath.Direct)) return;

            // Its end is heard like every other one: it starts anew, and the user learns that programs may have been outside.
            say(new HelperEvent.LogLine("Another program has removed the routes into the tunnel."));
            running.Process.Kill();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            SayMissing(error);
        }
    }

    public async Task TellTorReadyAsync(bool ready, CancellationToken cancel)
    {
        _torReady = ready;
        if (_running is not null && !await SwitchAsync(_running, cancel).ConfigureAwait(false)) throw new HelperException(HelperProblem.Internal, "The tunnel program did not take the word about Tor.");
    }

    private async Task<PreparedTunnel> PrepareAsync(RoutingPlan plan, CancellationToken cancel)
    {
        var prepared = PreparedTunnel.Of(plan, folder.AddTunnelFolder(), _computer);
        await prepared.WriteListsAsync(_computer.System, cancel).ConfigureAwait(false);

        var refusal = "";
        var bad = await ListSieve.FindBadAsync(prepared.Lists, async lists =>
        {
            var (passes, last) = await CheckAsync(prepared.WithLists(lists), cancel).ConfigureAwait(false);
            if (!passes) refusal = last;
            return passes;
        }).ConfigureAwait(false) ?? throw new HelperException(HelperProblem.TunnelDidNotStart, $"The configuration is refused: {refusal}");

        foreach (var name in bad) say(new HelperEvent.ListLeftOut(name));
        return prepared.WithLists([.. prepared.Lists.Except(bad)]);
    }

    /// <summary>Null: everything goes through the tunnel, so nobody has to be found.</summary>
    private ProgramFinder? FinderFor(PreparedTunnel prepared) =>
        prepared.Plan.Default == TrafficPath.Tor ? null : new ProgramFinder(system.Programs, prepared, _computer.System);

    /// <summary>Lets the tunnel program read the finished file without starting anything.</summary>
    private async Task<(bool Passes, string Last)> CheckAsync(PreparedTunnel prepared, CancellationToken cancel)
    {
        var file = await prepared.WriteConfigAsync(_computer.System, null, cancel).ConfigureAwait(false);
        var lines = new CoreLines(say);
        using var check = _computer.Start(core.Program, ["check", "--disable-color", "-c", file], prepared.Folder, lines.Add);
        try
        {
            return (await check.Ended.WaitAsync(CheckLimit, _time, cancel).ConfigureAwait(false) == 0, lines.Last);
        }
        catch (TimeoutException)
        {
            throw new HelperException(HelperProblem.TunnelDidNotStart, "The check of the configuration did not end.");
        }
        finally
        {
            // Until it is gone, its folder cannot be deleted.
            await check.KillAsync(StopLimit, _time).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// At most three times in a minute, counting those that failed. A program that hangs takes that minute for a single try,
    /// so the time counts as well: whoever is without a tunnel for so long has to hear of it. A try can have several starts,
    /// so there is a limit for all of it too.
    /// </summary>
    private async Task<bool> ComesBackAsync(CancellationToken cancel)
    {
        using var late = new CancellationTokenSource(RestartLimit, _time);
        using var over = CancellationTokenSource.CreateLinkedTokenSource(cancel, late.Token);
        var start = _time.GetTimestamp();
        while (_time.GetElapsedTime(start) < CountedFor && MayRestart())
        {
            Enter(TunnelState.Starting);
            try
            {
                await LaunchAsync(over.Token).ConfigureAwait(false);
                return true;
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                say(new HelperEvent.LogLine($"The tunnel did not come back in {RestartLimit.TotalSeconds} seconds"));
                return false;
            }
            catch (Exception error) when (error is HelperException or IOException or UnauthorizedAccessException)
            {
                say(new HelperEvent.LogLine($"The tunnel did not come back: {error.Message}"));
            }
        }

        return false;
    }

    /// <summary>With the two known reasons for which the second try works.</summary>
    private async Task LaunchAsync(CancellationToken cancel)
    {
        for (var tries = 1; ; tries++)
        {
            var (problem, detail) = await LaunchOnceAsync(cancel).ConfigureAwait(false);
            if (problem is null)
            {
                Enter(TunnelState.Running);
                return;
            }

            if (problem == CoreProblem.Ipv6AddressRefused && _plan!.Plan.Options.Ipv6)
            {
                // Kept for the later starts too: the restart after this refusal once ran into it again and gave up (#81).
                _plan = _plan.WithoutIpv6();
            }
            else if (problem == CoreProblem.AdapterStillThere && tries < TriesWithOldAdapter)
            {
                await Task.Delay(PauseForOldAdapter, _time, cancel).ConfigureAwait(false);
            }
            else
            {
                throw new HelperException(HelperProblem.TunnelDidNotStart, detail);
            }
        }
    }

    /// <returns>No problem: it runs, and names come from it.</returns>
    private async Task<(CoreProblem? Problem, string Detail)> LaunchOnceAsync(CancellationToken cancel)
    {
        // The start itself says what is wrong if the adapter does not go away.
        await cleanUp.WaitForAdapterAsync(cancel).ConfigureAwait(false);

        var torReady = new TorReadySwitch(FreePort(), RandomNumberGenerator.GetHexString(32));
        var file = await _plan!.WriteConfigAsync(_computer.System, torReady, cancel).ConfigureAwait(false);
        var lines = new CoreLines(say);
        if (_computer.HasRulesBeforeStart) await AddRulesAsync(cancel).ConfigureAwait(false);
        folder.Journal.Add(Change.TunnelProgram);
        var running = new RunningTunnel(_computer.Start(core.Program, ["run", "--disable-color", "-c", file, "-D", _plan.Folder], _plan.Folder, lines.Add), lines, torReady);

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var comesUp = ComeUpAsync(running, stop.Token);
        try
        {
            await Task.WhenAny(comesUp, running.Process.Ended).WaitAsync(StartLimit, _time, cancel).ConfigureAwait(false);
            if (!running.Process.Ended.IsCompleted)
            {
                await comesUp.ConfigureAwait(false);
                _running = running;
                running.Watch = WatchAsync(running);
                return (null, "");
            }

            say(new HelperEvent.CoreExited(await running.Process.Ended.ConfigureAwait(false), lines.Problem));
            await DropAsync(running).ConfigureAwait(false);
            return (lines.Problem, lines.Last);
        }
        catch (Exception error)
        {
            await DropAsync(running).ConfigureAwait(false);
            if (error is TimeoutException) throw new HelperException(HelperProblem.TunnelDidNotStart, $"{(lines.Started.IsCompleted ? "Names do not come from the tunnel" : "The tunnel program did not come up")} after {StartLimit.TotalSeconds} seconds. {lines.Last}");
            throw;
        }

        async Task DropAsync(RunningTunnel failed)
        {
            await stop.CancelAsync().ConfigureAwait(false);
            await failed.StopAsync(StopLimit, _time).ConfigureAwait(false);
            await comesUp.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            failed.Dispose();
        }
    }

    private async Task ComeUpAsync(RunningTunnel running, CancellationToken cancel)
    {
        await running.Lines.Started.WaitAsync(cancel).ConfigureAwait(false);
        blocks.LetTunnelOut(CleanUp.AdapterName);
        await torOnly.LetTunnelOutAsync(_plan!.Plan, CleanUp.AdapterName, cancel).ConfigureAwait(false);
        await PrepareSystemAsync(cancel).ConfigureAwait(false);
        await WaitForNameAsync(cancel).ConfigureAwait(false);
        if (!await SwitchAsync(running, cancel).ConfigureAwait(false)) throw new HelperException(HelperProblem.TunnelDidNotStart, "The tunnel program did not take the word about Tor.");
    }

    private async Task PrepareSystemAsync(CancellationToken cancel)
    {
        if (!folder.Journal.Changes.Contains(Change.FirewallRules)) await AddRulesAsync(cancel).ConfigureAwait(false);
        try
        {
            _computer.SetSearchDomains(CleanUp.AdapterName, _plan!.Plan.AllowLocalNetwork ? _plan.Plan.Names.HomeSuffixes : []);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            SayMissing(error);
        }
    }

    /// <summary>
    /// Not worth a failed start: with the firewall of Windows switched off its rules cannot be set, and the tunnel carries
    /// all the same.
    /// </summary>
    private async Task AddRulesAsync(CancellationToken cancel)
    {
        folder.Journal.Add(Change.FirewallRules);
        try
        {
            await _computer.AddRulesAsync(onlySomeApps: _plan!.Plan.Default == TrafficPath.Direct, cancel).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            SayMissing(error);
        }
    }

    private void SayMissing(Exception error) => say(new HelperEvent.LogLine($"The tunnel runs without a part of its settings: {error.Message}"));

    /// <summary>That the program runs proves nothing: names can still go past it. So one of them has to get a made-up address.</summary>
    private async Task WaitForNameAsync(CancellationToken cancel)
    {
        var plan = _plan!.Plan;
        while (true)
        {
            try
            {
                var addresses = await _computer.LookUpAsync(plan.Check.Name, cancel).WaitAsync(LookUpLimit, _time, cancel).ConfigureAwait(false);
                if (addresses.Any(plan.IsMadeUp)) return;
            }
            catch (TimeoutException)
            {
                // Asked again: Windows can wait for a server that is gone.
            }

            await Task.Delay(PauseBetweenLookUps, _time, cancel).ConfigureAwait(false);
        }
    }

    /// <summary>A program without a rule for a country or range has no switch.</summary>
    private async Task<bool> SwitchAsync(RunningTunnel running, CancellationToken cancel)
    {
        if (!SingBoxConfig.NeedsTorReady(_plan!.Plan)) return true;
        using var request = running.TorReady.Request(_torReady);
        return await _computer.SendAsync(request, cancel).ConfigureAwait(false) == HttpStatusCode.NoContent;
    }

    private async Task WatchAsync(RunningTunnel running)
    {
        var code = await running.Process.Ended.ConfigureAwait(false);
        if (running.IsStopping) return;

        // At once, and not when it is its turn: programs may be outside of the tunnel right now.
        say(new HelperEvent.CoreExited(code, running.Lines.Problem));
        ended(running);
    }

    private async Task EndProgramAsync()
    {
        if (_running is not { } running) return;
        _running = null;
        await running.StopAsync(StopLimit, _time).ConfigureAwait(false);
        running.Dispose();
    }

    private bool MayRestart()
    {
        while (_restarts.TryPeek(out var first) && _time.GetElapsedTime(first) >= CountedFor) _restarts.Dequeue();
        if (_restarts.Count >= RestartsPerMinute) return false;
        _restarts.Enqueue(_time.GetTimestamp());
        return true;
    }

    private void Enter(TunnelState state)
    {
        if (State == state) return;
        State = state;
        changed();
    }

    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }
}
