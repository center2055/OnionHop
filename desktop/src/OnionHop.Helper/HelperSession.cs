using System.Threading.Channels;
using OnionHop.Tunnel;

namespace OnionHop.Helper;

/// <summary>
/// The talk with one app, from its Hello to its end. Commands are carried out one after the other, and in the same row
/// stands the end of a tunnel program, so that nothing ever happens at the same time.
/// </summary>
internal sealed class HelperSession : IDisposable
{
    /// <summary>
    /// A tunnel program under load says a lot. If the app does not listen for a while, its lines are left out and never an
    /// answer.
    /// </summary>
    private const int MostLinesWaiting = 1000;

    /// <summary>
    /// A service is ended by telling all of its programs at once. So the app has heard it too, and only it knows that the user
    /// wants the block gone as well.
    /// </summary>
    private static readonly TimeSpan TimeForApp = TimeSpan.FromSeconds(10);

    private readonly HelperConnection _app;
    private readonly string _code;
    private readonly HelperFolder _folder;
    private readonly TimeProvider _time;
    private readonly CleanUp _cleanUp;
    private readonly BlockKeeper _blocks;
    private readonly TorOnlyKeeper _torOnly;
    private readonly TunnelRunner _tunnel;
    private readonly Channel<HelperEvent> _toApp = Channel.CreateUnbounded<HelperEvent>();
    private readonly Channel<Work> _work = Channel.CreateUnbounded<Work>();
    private readonly Lock _oneAtATime = new();
    private readonly CancellationTokenSource _gone = new();
    private CancellationTokenSource _replaced = new();

    /// <summary>What the app has heard last.</summary>
    private HelperState? _said;

    public HelperSession(HelperConnection app, string code, HelperFolder folder, CoreFolder core, SystemParts system)
    {
        (_app, _code, _folder, _time) = (app, code, folder, system.Time);
        _cleanUp = new CleanUp(folder, core, system.Computer, system.Time);
        _blocks = new BlockKeeper(system.Block, system.Programs, core, folder, Say, SayState);
        _torOnly = new TorOnlyKeeper(system.Firewall, core, system.Time, Say);
        _tunnel = new TunnelRunner(system, folder, core, _cleanUp, _blocks, _torOnly, Say, SayState, ended => Add(null, ended));
    }

    private HelperState State => new(_tunnel.State, _blocks.State, _blocks.OnlyApps, _torOnly.State);

    /// <summary>Returns when the app is gone or has said Quit, and nothing of the tunnel is left. The block stays.</summary>
    /// <param name="appGone">Ends with the process of the app.</param>
    /// <param name="toldToEnd">Ends when the system asks this program to end.</param>
    public async Task RunAsync(Task appGone, Task toldToEnd)
    {
        var gone = _gone.Token;
        var sending = SendAsync();
        var reading = ReadAsync();
        var watching = WatchAsync(appGone, toldToEnd);
        try
        {
            await WorkAsync(gone).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (gone.IsCancellationRequested)
        {
            // Nobody is left to talk to.
        }
        finally
        {
            if (_folder.IsMine) await _tunnel.StopAsync().ConfigureAwait(false);
            _toApp.Writer.Complete();
            await sending.ConfigureAwait(false);
            await _gone.CancelAsync().ConfigureAwait(false);
            _app.Dispose();
            await Task.WhenAll(reading, watching).ConfigureAwait(false);
        }
    }

    private async Task WorkAsync(CancellationToken gone)
    {
        // Whoever does not know the first word is no app of ours.
        if ((await _work.Reader.ReadAsync(gone).ConfigureAwait(false)).Command is not HelperCommand.Hello hello) return;
        if (hello.Protocol != HelperConnection.Protocol)
        {
            Say(new HelperEvent.Failed(HelperProblem.OtherProtocol, $"The helper speaks {HelperConnection.Protocol} and not {hello.Protocol}."));
            return;
        }

        var (found, left) = (false, (IReadOnlyList<string>)[]);
        try
        {
            if (await _folder.TakeAsync(gone).ConfigureAwait(false)) (found, left) = await _cleanUp.AfterEarlierHelperAsync().ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Say(new HelperEvent.Failed(HelperProblem.Internal, error.Message));
            return;
        }

        _blocks.TakeOver();

        // The app believes nothing before the Welcome. The rules and tasks of 3.x belong to step 23.
        var leftovers = new Leftovers(Tunnel: found, Block: _folder.IsMine && _blocks.State != BlockState.Off, Dns: false, OldVersion: false);
        _said = State;
        Say(new HelperEvent.Welcome(HelperConnection.Protocol, _code, _said, leftovers));
        SayLeft(left);
        if (_folder.IsMine) await _blocks.SettleAsync().ConfigureAwait(false);
        while (true)
        {
            var work = await NextAsync(gone).ConfigureAwait(false);
            if (work.Ended is not null)
            {
                await RestartAsync(work).ConfigureAwait(false);
                continue;
            }

            Say(await AnswerAsync(work, gone).ConfigureAwait(false));
            if (work.Command is HelperCommand.Quit) return;
        }
    }

    /// <summary>Looks at what others can change while there is nothing else to do: the block, the tunnel and the firewall.</summary>
    private async Task<Work> NextAsync(CancellationToken gone)
    {
        var next = _work.Reader.ReadAsync(gone).AsTask();
        while (true)
        {
            await ((Task)next).WaitAsync(BlockKeeper.TimeBetweenLooks, _time, CancellationToken.None).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (next.IsCompleted) return await next.ConfigureAwait(false);
            _blocks.Look();
            _tunnel.Look();
            SayState();
        }
    }

    private async Task RestartAsync(Work work)
    {
        // A chosen program that has been started since the last look would be outside until the tunnel is back.
        _blocks.Look();
        try
        {
            await _tunnel.RestartAsync(work.Ended!, work.Replaced).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The command that comes next says what happens to the tunnel.
        }
    }

    private async Task<HelperEvent> AnswerAsync(Work work, CancellationToken gone)
    {
        try
        {
            await CarryOutAsync(work.Command!, work.Replaced).ConfigureAwait(false);
            return new HelperEvent.Done();
        }
        catch (HelperException error)
        {
            return new HelperEvent.Failed(error.Problem, error.Message);
        }
        catch (OperationCanceledException) when (!gone.IsCancellationRequested)
        {
            return new HelperEvent.Failed(HelperProblem.TunnelDidNotStart, "A newer command came before the tunnel stood.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return new HelperEvent.Failed(HelperProblem.Internal, error.Message);
        }
    }

    private async Task CarryOutAsync(HelperCommand command, CancellationToken replaced)
    {
        switch (command)
        {
            case HelperCommand.SetTorOnly mode:
                if (mode.On) await _torOnly.SwitchOnAsync(mode.EnginePaths, replaced).ConfigureAwait(false);
                else await _torOnly.SwitchOffAsync().ConfigureAwait(false);
                SayState();
                break;
            case HelperCommand.StartTunnel start:
                await TakeFolderAsync(HelperProblem.TunnelDidNotStart, replaced).ConfigureAwait(false);
                await _tunnel.StartAsync(start.Plan, start.Block, replaced).ConfigureAwait(false);
                break;
            case HelperCommand.StopTunnel stop:
                if (_folder.IsMine) await StopAsync(stop.KeepBlock).ConfigureAwait(false);
                break;

            // The block was lifted before if the user has said so. Otherwise it stays.
            case HelperCommand.Quit:
                if (_folder.IsMine) await StopAsync(keepBlock: true).ConfigureAwait(false);
                break;
            case HelperCommand.TorReady ready:
                await _tunnel.TellTorReadyAsync(ready.Ready, replaced).ConfigureAwait(false);
                break;
            case HelperCommand.Repair:
                await TakeFolderAsync(HelperProblem.NotUndone, replaced).ConfigureAwait(false);
                await _tunnel.StopAsync().ConfigureAwait(false);
                await ReleaseAsync(await _cleanUp.RepairAsync().ConfigureAwait(false)).ConfigureAwait(false);
                break;
            case HelperCommand.ReleaseBlock:
                await TakeFolderAsync(HelperProblem.BlockNotReleased, replaced).ConfigureAwait(false);
                await _blocks.ReleaseAsync().ConfigureAwait(false);
                break;
            default:
                throw new HelperException(HelperProblem.Internal, "This command does not belong here.");
        }
    }

    private async Task StopAsync(bool keepBlock)
    {
        var left = await _tunnel.StopAsync().ConfigureAwait(false);
        if (keepBlock) AllUndone(left);
        else await ReleaseAsync(left).ConfigureAwait(false);
    }

    /// <summary>A block that stays is the worse news, so it is said first.</summary>
    /// <param name="left">What could not be undone of the tunnel.</param>
    private async Task ReleaseAsync(IReadOnlyList<string> left)
    {
        await _blocks.ReleaseAsync().ConfigureAwait(false);
        AllUndone(left);
    }

    /// <summary>The tunnel of another user is not touched, and two of them cannot stand at the same time.</summary>
    private async Task TakeFolderAsync(HelperProblem otherwise, CancellationToken cancel)
    {
        if (_folder.IsMine) return;
        if (!await _folder.TakeAsync(cancel).ConfigureAwait(false)) throw new HelperException(otherwise, "Another OnionHop on this computer has a tunnel.");

        // Since the Hello the other helper can have been ended by force.
        SayLeft((await _cleanUp.AfterEarlierHelperAsync().ConfigureAwait(false)).Left);
        _blocks.TakeOver();
        SayState();
        await _blocks.SettleAsync().ConfigureAwait(false);
    }

    private void SayLeft(IReadOnlyList<string> left)
    {
        foreach (var change in left) Say(new HelperEvent.NotUndone(change));
    }

    private static void AllUndone(IReadOnlyList<string> left)
    {
        if (left.Count > 0) throw new HelperException(HelperProblem.NotUndone, string.Join(" ", left));
    }

    public void Dispose()
    {
        _gone.Dispose();
        _replaced.Dispose();
    }

    private void SayState()
    {
        var now = State;
        if (now == _said) return;
        _said = now;
        Say(new HelperEvent.StateChanged(now));
    }

    private void Say(HelperEvent happened)
    {
        if (happened is HelperEvent.LogLine && _toApp.Reader.Count > MostLinesWaiting) return;
        _toApp.Writer.TryWrite(happened);
    }

    /// <summary>
    /// What still waits or runs is of no use once a newer command decides about the tunnel: nobody should wait for a start
    /// that he has just canceled.
    /// </summary>
    private void Add(HelperCommand? command, RunningTunnel? ended)
    {
        CancellationTokenSource? old = null;
        lock (_oneAtATime)
        {
            if (command is HelperCommand.StartTunnel or HelperCommand.StopTunnel or HelperCommand.Repair or HelperCommand.Quit)
            {
                old = _replaced;
                _replaced = CancellationTokenSource.CreateLinkedTokenSource(_gone.Token);
            }

            _work.Writer.TryWrite(new Work(command, ended, _replaced.Token));
        }

        old?.Cancel();
    }

    private async Task ReadAsync()
    {
        try
        {
            while (await _app.ReadCommandAsync(_gone.Token).ConfigureAwait(false) is { } command) Add(command, null);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or OperationCanceledException or ObjectDisposedException)
        {
            // The app was ended, or somebody speaks another language. Both are the end.
        }

        await _gone.CancelAsync().ConfigureAwait(false);
    }

    private async Task WatchAsync(Task appGone, Task toldToEnd)
    {
        await Task.WhenAny(appGone, WaitForAppAsync()).ConfigureAwait(false);
        await _gone.CancelAsync().ConfigureAwait(false);

        async Task WaitForAppAsync()
        {
            await toldToEnd.WaitAsync(_gone.Token).ConfigureAwait(false);
            await Task.Delay(TimeForApp, _time, _gone.Token).ConfigureAwait(false);
        }
    }

    private async Task SendAsync()
    {
        try
        {
            await foreach (var happened in _toApp.Reader.ReadAllAsync(CancellationToken.None).ConfigureAwait(false)) await _app.SendAsync(happened, _gone.Token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or OperationCanceledException or ObjectDisposedException)
        {
            await _gone.CancelAsync().ConfigureAwait(false);
        }
    }

    /// <summary>One of the first two. The last one is canceled when a newer command has come, or when the app is gone.</summary>
    private sealed record Work(HelperCommand? Command, RunningTunnel? Ended, CancellationToken Replaced);
}
