using System.Threading.Channels;
using OnionHop.Tunnel;

namespace OnionHop.Helper;

/// <summary>
/// The talk with one app, from its Hello to its end. Commands are carried out one after the other, and in the same row
/// stands the end of a tunnel program, so that nothing ever happens at the same time.
/// </summary>
internal sealed class HelperSession(HelperConnection app, string code, HelperFolder folder, CoreFolder core, IComputer computer, TimeProvider time) : IDisposable
{
    /// <summary>
    /// A tunnel program under load says a lot. If the app does not listen for a while, its lines are left out and never an
    /// answer.
    /// </summary>
    private const int MostLinesWaiting = 1000;

    private readonly Channel<HelperEvent> _toApp = Channel.CreateUnbounded<HelperEvent>();
    private readonly Channel<Work> _work = Channel.CreateUnbounded<Work>();
    private readonly CleanUp _cleanUp = new(folder, core, computer, time);
    private readonly Lock _oneAtATime = new();
    private readonly CancellationTokenSource _gone = new();
    private CancellationTokenSource _replaced = new();

    public static HelperState StateOf(TunnelState tunnel) => new(tunnel, BlockState.Off, TorOnly: false);

    /// <summary>Returns when the app is gone or has said Quit, and nothing of the tunnel is left.</summary>
    /// <param name="appGone">Ends with the process of the app.</param>
    public async Task RunAsync(Task appGone)
    {
        var gone = _gone.Token;
        var sending = SendAsync();
        var reading = ReadAsync();
        var watching = WatchAsync(appGone);
        var tunnel = new TunnelRunner(computer, folder, core, _cleanUp, time, Say, ended => Add(null, ended));
        try
        {
            await WorkAsync(tunnel, gone).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (gone.IsCancellationRequested)
        {
            // Nobody is left to talk to.
        }
        finally
        {
            if (folder.IsMine) await tunnel.StopAsync().ConfigureAwait(false);
            _toApp.Writer.Complete();
            await sending.ConfigureAwait(false);
            await _gone.CancelAsync().ConfigureAwait(false);
            app.Dispose();
            await Task.WhenAll(reading, watching).ConfigureAwait(false);
        }
    }

    private async Task WorkAsync(TunnelRunner tunnel, CancellationToken gone)
    {
        // Whoever does not know the first word is no app of ours.
        if ((await _work.Reader.ReadAsync(gone).ConfigureAwait(false)).Command is not HelperCommand.Hello hello) return;
        if (hello.Protocol != HelperConnection.Protocol)
        {
            Say(new HelperEvent.Failed(HelperProblem.OtherProtocol, $"The helper speaks {HelperConnection.Protocol} and not {hello.Protocol}."));
            return;
        }

        var found = new Leftovers(Tunnel: false, Block: false, Dns: false, OldVersion: false);
        IReadOnlyList<string> left = [];
        try
        {
            if (await folder.TakeAsync(gone).ConfigureAwait(false)) (found, left) = await _cleanUp.AfterEarlierHelperAsync().ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Say(new HelperEvent.Failed(HelperProblem.Internal, error.Message));
            return;
        }

        // The app believes nothing before the Welcome.
        Say(new HelperEvent.Welcome(HelperConnection.Protocol, code, StateOf(tunnel.State), found));
        SayLeft(left);
        await foreach (var work in _work.Reader.ReadAllAsync(gone).ConfigureAwait(false))
        {
            if (work.Ended is not null)
            {
                await RestartAsync(tunnel, work).ConfigureAwait(false);
                continue;
            }

            Say(await AnswerAsync(tunnel, work, gone).ConfigureAwait(false));
            if (work.Command is HelperCommand.Quit) return;
        }
    }

    private static async Task RestartAsync(TunnelRunner tunnel, Work work)
    {
        try
        {
            await tunnel.RestartAsync(work.Ended!, work.Replaced).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The command that comes next says what happens to the tunnel.
        }
    }

    private async Task<HelperEvent> AnswerAsync(TunnelRunner tunnel, Work work, CancellationToken gone)
    {
        try
        {
            await CarryOutAsync(work.Command!, tunnel, work.Replaced).ConfigureAwait(false);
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

    private async Task CarryOutAsync(HelperCommand command, TunnelRunner tunnel, CancellationToken replaced)
    {
        switch (command)
        {
            // The block is part of step 19. A tunnel without the block that was asked for would be a wrong promise.
            case HelperCommand.StartTunnel { Block: true }:
                throw new HelperException(HelperProblem.BlockNotConfirmed, "This version cannot block yet.");
            case HelperCommand.SetTorOnly:
                throw new HelperException(HelperProblem.TorOnlyRefused, "This version has no Tor-only mode yet.");
            case HelperCommand.StartTunnel start:
                await TakeFolderAsync(replaced).ConfigureAwait(false);
                await tunnel.StartAsync(start.Plan, replaced).ConfigureAwait(false);
                break;
            case HelperCommand.StopTunnel or HelperCommand.Quit:
                if (folder.IsMine) AllUndone(await tunnel.StopAsync().ConfigureAwait(false));
                break;
            case HelperCommand.TorReady ready:
                await tunnel.TellTorReadyAsync(ready.Ready, replaced).ConfigureAwait(false);
                break;
            case HelperCommand.Repair:
                await TakeFolderAsync(replaced).ConfigureAwait(false);
                await tunnel.StopAsync().ConfigureAwait(false);
                AllUndone(await _cleanUp.RepairAsync().ConfigureAwait(false));
                break;
            case HelperCommand.ReleaseBlock:
                break;
            default:
                throw new HelperException(HelperProblem.Internal, "This command does not belong here.");
        }
    }

    /// <summary>The tunnel of another user is not touched, and two of them cannot stand at the same time.</summary>
    private async Task TakeFolderAsync(CancellationToken cancel)
    {
        if (folder.IsMine) return;
        if (!await folder.TakeAsync(cancel).ConfigureAwait(false)) throw new HelperException(HelperProblem.TunnelDidNotStart, "Another OnionHop on this computer has a tunnel.");

        // Since the Hello the other helper can have been ended by force.
        SayLeft((await _cleanUp.AfterEarlierHelperAsync().ConfigureAwait(false)).Left);
    }

    private void SayLeft(IReadOnlyList<string> left)
    {
        foreach (var change in left) Say(new HelperEvent.LogLine($"Not undone: {change}"));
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
            while (await app.ReadCommandAsync(_gone.Token).ConfigureAwait(false) is { } command) Add(command, null);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or OperationCanceledException or ObjectDisposedException)
        {
            // The app was ended, or somebody speaks another language. Both are the end.
        }

        await _gone.CancelAsync().ConfigureAwait(false);
    }

    private async Task WatchAsync(Task appGone)
    {
        await appGone.WaitAsync(_gone.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        await _gone.CancelAsync().ConfigureAwait(false);
    }

    private async Task SendAsync()
    {
        try
        {
            await foreach (var happened in _toApp.Reader.ReadAllAsync(CancellationToken.None).ConfigureAwait(false)) await app.SendAsync(happened, _gone.Token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or OperationCanceledException or ObjectDisposedException)
        {
            await _gone.CancelAsync().ConfigureAwait(false);
        }
    }

    /// <summary>One of the first two. The last one is canceled when a newer command has come, or when the app is gone.</summary>
    private sealed record Work(HelperCommand? Command, RunningTunnel? Ended, CancellationToken Replaced);
}
