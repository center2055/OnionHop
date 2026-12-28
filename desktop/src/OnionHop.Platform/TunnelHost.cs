using System.Collections.Immutable;
using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Platform.Linux;
using OnionHop.Platform.Windows;
using OnionHop.Tunnel;

namespace OnionHop.Platform;

/// <summary>The helper as the app sees it, the same for all systems. How it is started differs: <see cref="IHelperStarter"/>.</summary>
public sealed class TunnelHost : ITunnelHost
{
    /// <summary>It may clean up after an earlier one and wait for one that is just ending before it answers.</summary>
    internal static readonly TimeSpan WelcomeLimit = TimeSpan.FromSeconds(60);

    /// <summary>The helper has shorter limits for each step and says which one has failed. This one is for a helper that hangs.</summary>
    internal static readonly TimeSpan StartLimit = TimeSpan.FromMinutes(5);

    /// <summary>
    /// A helper that is just starting its program again answers only afterwards, and it must not be taken for one that hangs:
    /// that would tear down a tunnel that is about to come back.
    /// </summary>
    internal static readonly TimeSpan CommandLimit = TimeSpan.FromMinutes(3);

    /// <summary>Its commands are slow, and there can be hundreds of rules of others.</summary>
    internal static readonly TimeSpan FirewallLimit = TimeSpan.FromMinutes(15);

    private readonly IHelperStarter _starter;
    private readonly HelperQuestion _question;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _oneQuestion = new(1, 1);
    private HelperTalk? _talk;
    private volatile bool _hasTunnel;

    internal TunnelHost(IHelperStarter starter, TimeProvider time) => (_starter, _question, _time) = (starter, new HelperQuestion(starter), time);

    public event Action<HelperEvent>? Happened;

    public event Action<Reason>? Lost;

    public bool IsRunning => _hasTunnel && _talk is { IsOver: false };

    /// <summary>macOS follows in step 21.</summary>
    public static TunnelHost OfThisComputer(TimeProvider time) => new(
        OperatingSystem.IsWindows() ? WindowsHelperStarter.OfThisComputer(time) : OperatingSystem.IsLinux() ? LinuxHelperStarter.OfThisComputer(time) : new NoStarter(),
        time);

    public async Task<Reason?> AskPermissionAsync(CancellationToken cancel)
    {
        await _oneQuestion.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            if (_talk is { IsOver: false }) return null;
            var (code, helper) = await _question.AskAsync(cancel).ConfigureAwait(false);
            var talk = new HelperTalk(new HelperConnection(helper), code, Hear, Over);
            talk.Begin();
            var refusal = await WelcomeAsync(talk, code, cancel).ConfigureAwait(false);
            if (refusal is null) _talk = talk;
            return refusal;
        }
        catch (ReasonException error)
        {
            return error.Reason;
        }
        finally
        {
            _oneQuestion.Release();
        }
    }

    public async Task<Reason?> StartAsync(RoutingPlan plan, bool block, CancellationToken cancel)
    {
        if (_talk is not { } talk) return new Reason(ReasonCode.HelperDidNotStart, "There is no helper.");

        // The helper looks at it again. But a plan beyond the limits can also be too long for the pipe.
        if (PlanCheck.Check(plan) is { } wrong) return new Reason(ReasonCode.Internal, $"The plan is refused: {wrong}.");
        var answer = talk.AskAsync(new HelperCommand.StartTunnel(plan, block));
        try
        {
            return ReasonOf(await answer.WaitAsync(StartLimit, _time, cancel).ConfigureAwait(false));
        }
        catch (Exception error) when (error is TimeoutException or OperationCanceledException)
        {
            // Otherwise it could come up later, when nobody expects it any more (3.13). This also ends the start itself.
            await StopAsync(block).ConfigureAwait(false);
            if (error is OperationCanceledException) throw;
            return new Reason(ReasonCode.TunnelStartFailed, "The helper did not answer in time.");
        }
    }

    public Task<Reason?> StopAsync(bool keepBlock) => TellAsync(new HelperCommand.StopTunnel(keepBlock));

    /// <summary>Only an administrator can lift a block, so without a helper it stays.</summary>
    public Task<Reason?> ReleaseBlockAsync() => _talk is { IsOver: false }
        ? TellAsync(new HelperCommand.ReleaseBlock())
        : Task.FromResult(_starter.Look().IsBlocked ? new Reason(ReasonCode.BlockNotReleased, "There is no helper.") : null);

    public Task<Reason?> TellTorReadyAsync(bool ready) => TellAsync(new HelperCommand.TorReady(ready));

    public async Task<Reason?> RepairAsync(bool ofOldVersion, CancellationToken cancel) =>
        await AskPermissionAsync(cancel).ConfigureAwait(false) ?? await TellAsync(new HelperCommand.Repair(ofOldVersion)).ConfigureAwait(false);

    public async Task<Reason?> SetTorOnlyAsync(bool isOn, ImmutableArray<string> programs, CancellationToken cancel) =>
        await AskPermissionAsync(cancel).ConfigureAwait(false) ?? await TellAsync(_talk!, new HelperCommand.SetTorOnly(isOn, programs), FirewallLimit).ConfigureAwait(false);

    public HelperTraces Look()
    {
        var seen = _starter.Look();
        return _talk is { IsOver: false } ? HelperTraces.None with { TorOnly = seen.TorOnly, HasOldVersionLeft = seen.HasOldVersionLeft } : seen;
    }

    /// <summary>Tells the helper to undo everything and to end.</summary>
    public async ValueTask DisposeAsync()
    {
        await _question.DisposeAsync().ConfigureAwait(false);
        if (_talk is not { } talk) return;

        // First of all, so that its end surprises nobody.
        _talk = null;
        await TellAsync(talk, new HelperCommand.Quit(), CommandLimit).ConfigureAwait(false);
        await talk.DisposeAsync().ConfigureAwait(false);
    }

    private void Hear(HelperEvent said)
    {
        if (said is HelperEvent.StateChanged(var state)) _hasTunnel = state.Tunnel == TunnelState.Running;
        Happened?.Invoke(said);
    }

    /// <summary>Null: whoever has connected is the helper that was started for this app.</summary>
    private async Task<Reason?> WelcomeAsync(HelperTalk talk, string code, CancellationToken cancel)
    {
        Reason? refusal;
        try
        {
            refusal = await talk.AskAsync(new HelperCommand.Hello(HelperConnection.Protocol)).WaitAsync(WelcomeLimit, _time, cancel).ConfigureAwait(false) switch
            {
                HelperEvent.Welcome welcome when welcome.Code == code && welcome.Protocol == HelperConnection.Protocol => null,
                HelperEvent.Failed failed => HelperReasons.Of(failed),
                null => new Reason(ReasonCode.HelperDidNotStart, "The helper ended before it said a word."),
                _ => new Reason(ReasonCode.HelperDidNotStart, "Another program has answered in the place of the helper."),
            };
        }
        catch (TimeoutException)
        {
            refusal = new Reason(ReasonCode.HelperTooSlow, "The helper has connected but does not answer.");
        }
        catch (OperationCanceledException)
        {
            await talk.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        if (refusal is not null) await talk.DisposeAsync().ConfigureAwait(false);
        return refusal;
    }

    /// <summary>Without a helper there is nothing to undo or to tell.</summary>
    private Task<Reason?> TellAsync(HelperCommand command) => _talk is { } talk ? TellAsync(talk, command, CommandLimit) : Task.FromResult<Reason?>(null);

    private async Task<Reason?> TellAsync(HelperTalk talk, HelperCommand command, TimeSpan limit)
    {
        try
        {
            return ReasonOf(await talk.AskAsync(command).WaitAsync(limit, _time).ConfigureAwait(false));
        }
        catch (TimeoutException)
        {
            // It undoes everything as soon as it sees that the pipe is closed.
            await talk.DisposeAsync().ConfigureAwait(false);
            return new Reason(ReasonCode.HelperTooSlow, $"The helper did not answer {command.GetType().Name} in time.");
        }
    }

    /// <summary>Before its Welcome a talk is not the current one, and whoever has asked for the rights gets the reason.</summary>
    private void Over(HelperTalk talk)
    {
        if (talk == _talk) Lost?.Invoke(new Reason(ReasonCode.TunnelStopped, "The helper has ended."));
    }

    private static Reason? ReasonOf(HelperEvent? answer) => answer switch
    {
        null => new Reason(ReasonCode.TunnelStopped, "The helper has ended."),
        HelperEvent.Failed failed => HelperReasons.Of(failed),
        _ => null,
    };

    private sealed class NoStarter : IHelperStarter
    {
        public Task<Stream> StartAsync(string code, CancellationToken cancel) => throw new ReasonException(new Reason(ReasonCode.NotInThisVersion, "The helper"));

        public HelperTraces Look() => HelperTraces.None;
    }
}
