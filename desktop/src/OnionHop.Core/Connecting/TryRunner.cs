using System.Collections.Immutable;
using OnionHop.Core.Bridges;
using OnionHop.Core.Engines;
using OnionHop.Core.Planning;

namespace OnionHop.Core.Connecting;

/// <summary>One way after the other, until real data comes through one of them.</summary>
/// <param name="Engine">The program that speaks Tor.</param>
/// <param name="Plan">The tries in their order.</param>
/// <param name="Start">How the engine starts. The bridges come from the try.</param>
/// <param name="LookAround">
/// After a first try that looks blocked: what is still worth a try. The plan has a problem if that is nothing.
/// </param>
/// <param name="Show">Gets all tries so far, how many there are to be, and whether Tor is ready already.</param>
internal sealed record Round(ITorEngine Engine, AttemptPlan Plan, EngineStart Start, Func<Attempt, CancellationToken, Task<AttemptPlan>> LookAround, Action<ImmutableArray<Attempt>, int, bool> Show);

/// <summary>An engine through which real data comes.</summary>
/// <param name="Session">The engine.</param>
/// <param name="Way">How it got into Tor.</param>
/// <param name="Since">When the first data came.</param>
/// <param name="Seen">What the check has shown just now. Null: that is too long ago.</param>
internal sealed record Link(ITorSession Session, Way Way, DateTimeOffset Since, Sighting? Seen);

/// <summary>Either a link or the reason why there is none.</summary>
internal sealed record RoundEnd(Link? Link, Reason? Reason)
{
    public static RoundEnd Failed(Reason reason) => new(null, reason);
}

internal sealed class TryRunner(ConnectionParts parts, EngineSlot slot, WayFinder ways)
{
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    /// <summary>An engine that was started and cannot be asked. It has shorter limits of its own.</summary>
    private static readonly TimeSpan TimeToStart = TimeSpan.FromMinutes(3);

    /// <summary>
    /// If none works, the reason is the one that ended the tries, else that of the try that came furthest: the last try is
    /// often a way that nobody expected to work.
    /// </summary>
    public async Task<RoundEnd> RunAsync(Round round, CancellationToken stop)
    {
        var tries = round.Plan.Attempts.ToList();
        var putOff = new List<PlannedAttempt>();
        var ended = ImmutableArray<Attempt>.Empty;
        for (var i = 0; i < tries.Count; i++)
        {
            var (before, planned) = (ended, tries[i]);
            var (end, link, isPutOff) = await TryAsync(round, planned, i + 1, OthersWait(i), (attempt, isReady) => round.Show(before.Add(attempt), tries.Count + putOff.Count, isReady), stop).ConfigureAwait(false);
            ended = ended.Add(end);
            ways.Remember(end);
            if (link is not null) return new RoundEnd(link, null);

            await slot.StopAsync().ConfigureAwait(false);
            if (ReasonTable.Of(end.Reason!.Code).EndsTries) return RoundEnd.Failed(end.Reason);
            if (isPutOff)
            {
                putOff.Add(planned);
                continue;
            }

            var ofThisKind = ended.Count(attempt => attempt.Way.Transport == end.Way.Transport);
            if (ways.Again(planned, end, ofThisKind) is { } again)
            {
                tries.Insert(i + 1, again);
                continue;
            }

            if (i == 0 && tries.Count > 1 && LooksBlocked(end))
            {
                var rest = await round.LookAround(end, stop).ConfigureAwait(false);
                if (rest.Problem is { } nobody) return RoundEnd.Failed(nobody);
                tries = [planned, .. rest.Attempts];
            }

            // Before those that were silent in the test, and before the direct way where that is the last hope.
            if (OthersWait(i)) continue;
            tries.InsertRange(i + 1, putOff);
            putOff.Clear();
        }

        return RoundEnd.Failed(ended.MaxBy(attempt => attempt.Percent)!.Reason!);

        // A kind of bridge that has answered the test comes for the first time after this try.
        bool OthersWait(int now) => tries.Skip(now + 1).Any(other => ways.HasAnswered(other.Way.Transport) && !tries.Take(now + 1).Any(had => had.Way.Transport == other.Way.Transport));
    }

    /// <summary>
    /// Nobody has answered, or only a relay that the censor has missed. Then Tor hangs before it has the list of the others.
    /// </summary>
    private static bool LooksBlocked(Attempt end) =>
        end.Reason!.Code is ReasonCode.NothingAnswered or ReasonCode.NoConnectionToBridge or ReasonCode.HandshakeNotFinished
        || end.Reason.Code == ReasonCode.DownloadStalled && end.Reached < BootstrapStage.Relays;

    private async Task<(Attempt End, Link? Link, bool IsPutOff)> TryAsync(Round round, PlannedAttempt planned, int number, bool othersWait, Action<Attempt, bool> show, CancellationToken stop)
    {
        var started = parts.Time.GetTimestamp();
        var attempt = new Attempt(
            number, planned.Way, planned.Origin, parts.Time.GetUtcNow(), TimeSpan.Zero, Percent: 0, BootstrapStage.NotStarted,
            planned.Bridges.Length, ways.AnsweredOf(planned), AttemptResult.Running, Reason: null);
        Show(attempt, isReady: false);
        Reason? reason;
        var isPutOff = false;
        try
        {
            var session = await StartAsync(round, planned, stop).ConfigureAwait(false);
            (reason, isPutOff) = await FollowAsync(session, planned, planned.BudgetIsExact ? started : parts.Time.GetTimestamp(), othersWait, Reached, stop).ConfigureAwait(false);
            if (reason is null)
            {
                Show(attempt, isReady: true);
                Sighting? seen = null;
                reason = await Step.RunAsync(CheckAsync, ReasonCode.NoTraffic, session.Exited, stop).ConfigureAwait(false);
                if (reason is null)
                {
                    Show(attempt with { Result = AttemptResult.Works }, isReady: true);
                    return (attempt, new Link(session, planned.Way, parts.Time.GetUtcNow(), seen), false);
                }

                async Task<Reason?> CheckAsync(CancellationToken cancel)
                {
                    var check = await parts.CheckTraffic(round.Start.SocksPort, cancel).ConfigureAwait(false);
                    seen = new Sighting(check, await session.ReadRouteAsync(cancel).ConfigureAwait(false));
                    return check.Problem;
                }
            }
        }
        catch (Exception) when (stop.IsCancellationRequested)
        {
            Show(attempt with { Result = AttemptResult.Canceled, Reason = new Reason(ReasonCode.Canceled) }, isReady: false);
            throw;
        }
        catch (Exception error)
        {
            reason = Step.ReasonFor(error, ReasonCode.EngineStopped);
        }

        Show(attempt with { Result = AttemptResult.Failed, Reason = Explained(reason, attempt) }, isReady: false);
        return (attempt, null, isPutOff);

        void Reached(int percent) => Show(attempt with { Percent = percent, Reached = BootstrapStages.Of(percent, planned.Way.Transport) }, isReady: false);

        void Show(Attempt now, bool isReady)
        {
            attempt = now with { Elapsed = parts.Time.GetElapsedTime(started) };
            show(attempt, isReady);
        }
    }

    private async Task<ITorSession> StartAsync(Round round, PlannedAttempt planned, CancellationToken stop)
    {
        using var late = new CancellationTokenSource(planned.BudgetIsExact && planned.Budget < TimeToStart ? planned.Budget : TimeToStart, parts.Time);
        using var over = CancellationTokenSource.CreateLinkedTokenSource(stop, late.Token);
        return await slot.StartAsync(round.Engine, round.Start with { Bridges = planned.Bridges }, over.Token).ConfigureAwait(false);
    }

    /// <summary>Until the engine is ready or <see cref="AttemptDeadline"/> ends the try. No reason: it is ready.</summary>
    private async Task<(Reason? Reason, bool IsPutOff)> FollowAsync(ITorSession session, PlannedAttempt planned, long begun, bool othersWait, Action<int> reached, CancellationToken stop)
    {
        using var over = CancellationTokenSource.CreateLinkedTokenSource(stop);
        using var clock = new PeriodicTimer(Second, parts.Time);
        var reports = session.Progress.GetAsyncEnumerator(over.Token);
        var next = reports.MoveNextAsync().AsTask();
        var tick = clock.WaitForNextTickAsync(over.Token).AsTask();
        var (now, moved) = (new BootstrapProgress(0), begun);
        try
        {
            while (true)
            {
                await Task.WhenAny(next, tick).ConfigureAwait(false);
                stop.ThrowIfCancellationRequested();
                if (next.IsCompleted)
                {
                    if (!await next.ConfigureAwait(false)) return (await session.Exited.WaitAsync(stop).ConfigureAwait(false), false);
                    if (reports.Current.Percent > now.Percent) moved = parts.Time.GetTimestamp();
                    now = reports.Current with { Percent = Math.Max(now.Percent, reports.Current.Percent) };
                    reached(now.Percent);
                    if (now.Percent >= 100) return (null, false);
                    next = reports.MoveNextAsync().AsTask();
                }

                if (tick.IsCompleted) tick = clock.WaitForNextTickAsync(over.Token).AsTask();
                var decision = AttemptDeadline.Decide(planned, parts.Time.GetElapsedTime(begun), now.Percent, parts.Time.GetElapsedTime(moved), othersWait);
                if (decision is DeadlineDecision.End or DeadlineDecision.LetOthersFirst)
                {
                    return (now.Problem ?? new Reason(BootstrapStages.Of(now.Percent, planned.Way.Transport).WhenStuck(), $"Stopped at {now.Percent} percent"), decision == DeadlineDecision.LetOthersFirst);
                }
            }
        }
        finally
        {
            // The reports have only one reader, and he has to be gone before the next one comes.
            await over.CancelAsync().ConfigureAwait(false);
            await Task.WhenAll([(Task)next, tick]).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            await reports.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The bridges have answered OnionHop itself a moment ago, and the bridge program does not reach them. So something on
    /// this computer keeps it from the network (#74). The provider would have stopped both.
    /// </summary>
    private static Reason Explained(Reason reason, Attempt attempt) =>
        reason.Code == ReasonCode.NoConnectionToBridge && attempt.BridgesAnswered > 0 && attempt.Way.Transport != Transport.Plain
            ? new Reason(ReasonCode.TransportBlockedLocally, $"{attempt.BridgesAnswered} bridges answered OnionHop itself. {reason.Detail}")
            : reason;
}
