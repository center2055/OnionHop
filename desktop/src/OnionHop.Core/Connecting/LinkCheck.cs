using OnionHop.Core.Bridges;
using OnionHop.Core.Covering;

namespace OnionHop.Core.Connecting;

/// <summary>What one look at a connection has shown.</summary>
/// <param name="Problem">Null: real data comes through.</param>
/// <param name="Exit">What websites see. Null: not known this time.</param>
/// <param name="Route">The relays of the check request, which are those of a browser too.</param>
/// <param name="IsOnline">Whether anybody answers past Tor. Asked only if there is a problem.</param>
internal sealed record Look(Reason? Problem, ExitInfo? Exit, RouteInfo Route, bool IsOnline);

/// <summary>Looks whether a connection that stands still carries, and where it comes out.</summary>
internal sealed class LinkCheck(ConnectionParts parts, EngineSlot engine, Cover cover)
{
    /// <summary>A Tor that was paused in time has a page again after one or two seconds.</summary>
    private static readonly TimeSpan TimeForPage = TimeSpan.FromSeconds(15), TimeForSnowflake = TimeSpan.FromSeconds(40);

    private const int MostPushes = 3;

    /// <param name="link">The connection.</param>
    /// <param name="socksPort">The port of its engine.</param>
    /// <param name="seen">A check that was just made. Null: makes one.</param>
    /// <param name="cancel">Nobody wants to know any more.</param>
    public async Task<Look> RunAsync(Link link, int socksPort, CheckResult? seen, CancellationToken cancel)
    {
        seen ??= await CheckAsync(socksPort, cancel).ConfigureAwait(false);
        if (seen.Problem is not null)
        {
            var isOnline = await parts.Network.AnybodyAnswers(cancel).ConfigureAwait(false);
            return new Look(seen.Problem, null, RouteInfo.Unknown, isOnline);
        }

        var route = await link.Session.ReadRouteAsync(cancel).ConfigureAwait(false);
        // Arti tells neither which relays a page has taken nor when it takes others. With the real one the address of this
        // check was not that of a browser right afterwards, and none is better than a wrong one.
        var isLasting = route.Knowledge != RouteKnowledge.EngineDoesNotTell;
        return new Look(null, isLasting && seen.Exit is { } address ? new ExitInfo(address, route.Exit?.Country) : null, route, IsOnline: true);
    }

    /// <summary>
    /// After the tunnel program has started again. Sometimes Tor still thinks that its relays are gone. Off and on for a
    /// moment helps then (E1), and if that does not help either, only a new Tor does.
    /// </summary>
    public async Task<Look> ComeBackAsync(Link link, int socksPort, CancellationToken cancel)
    {
        var limit = link.Way.Transport == Transport.Snowflake ? TimeForSnowflake : TimeForPage;
        for (var pushes = 0; ; pushes++)
        {
            var seen = await CheckInAsync(limit, socksPort, cancel).ConfigureAwait(false);
            if (seen.Problem is null)
            {
                var problem = await cover.CheckTunnelAsync(cancel).ConfigureAwait(false);
                return problem is null ? await RunAsync(link, socksPort, seen, cancel).ConfigureAwait(false) : throw new ReasonException(problem);
            }

            if (pushes == MostPushes) return new Look(seen.Problem, null, RouteInfo.Unknown, IsOnline: true);
            await engine.PushAsync(parts.Time, cancel).ConfigureAwait(false);
        }
    }

    private async Task<CheckResult> CheckInAsync(TimeSpan limit, int socksPort, CancellationToken cancel)
    {
        using var late = new CancellationTokenSource(limit, parts.Time);
        using var over = CancellationTokenSource.CreateLinkedTokenSource(cancel, late.Token);
        try
        {
            return await CheckAsync(socksPort, over.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            return new CheckResult(new Reason(ReasonCode.NoTraffic, "No page after the tunnel came back"), null);
        }
    }

    /// <summary>A check that breaks has not seen real data, whatever broke.</summary>
    private async Task<CheckResult> CheckAsync(int socksPort, CancellationToken cancel)
    {
        try
        {
            return await parts.CheckTraffic(socksPort, cancel).ConfigureAwait(false);
        }
        catch (Exception error) when (!cancel.IsCancellationRequested)
        {
            return new CheckResult(Step.ReasonFor(error, ReasonCode.NoTraffic), null);
        }
    }
}
