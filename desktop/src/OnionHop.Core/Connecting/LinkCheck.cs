using OnionHop.Core.Bridges;
using OnionHop.Core.Covering;

namespace OnionHop.Core.Connecting;

/// <summary>What one look at a connection has shown.</summary>
/// <param name="Problem">Null: real data comes through.</param>
/// <param name="Exit">What websites see. Null: not known this time.</param>
/// <param name="Route">The relays of the check request, which are those of a browser too.</param>
/// <param name="IsOnline">Whether anybody answers past Tor. Asked only if there is a problem.</param>
/// <param name="IsExitUncertain">Tor has changed the exit again and again meanwhile, so another look soon can tell more.</param>
internal sealed record Look(Reason? Problem, ExitInfo? Exit, RouteInfo Route, bool IsOnline, bool IsExitUncertain = false);

/// <summary>A check, and the relays that a page had right after it.</summary>
internal sealed record Sighting(CheckResult Check, RouteInfo Route);

/// <summary>Looks whether a connection that stands still carries, and where it comes out.</summary>
internal sealed class LinkCheck(ConnectionParts parts, EngineSlot engine, Cover cover, UpstreamProxy? proxy)
{
    /// <summary>A Tor that was paused in time has a page again after one or two seconds.</summary>
    private static readonly TimeSpan TimeForPage = TimeSpan.FromSeconds(15), TimeForSnowflake = TimeSpan.FromSeconds(40);

    private const int MostPushes = 3, MostChecks = 2;

    /// <summary>
    /// The address comes from a website and the relays from Tor. If Tor changes the exit between the two, or if nobody knew it
    /// before, they may not belong together. Then it is checked once more, because a wrong address is worse than one more request.
    /// </summary>
    /// <param name="link">The connection.</param>
    /// <param name="socksPort">The port of its engine.</param>
    /// <param name="seen">A check that was made before. Null: makes one.</param>
    /// <param name="before">The relays of a page until now. Null: asks for them.</param>
    /// <param name="cancel">Nobody wants to know any more.</param>
    public async Task<Look> RunAsync(Link link, int socksPort, CheckResult? seen, RouteInfo? before, CancellationToken cancel)
    {
        before ??= await link.Session.ReadRouteAsync(cancel).ConfigureAwait(false);
        seen ??= await CheckAsync(socksPort, cancel).ConfigureAwait(false);
        for (var checks = 1; ; checks++)
        {
            if (seen.Problem is not null) return new Look(seen.Problem, null, RouteInfo.Unknown, await parts.Network.AnybodyAnswers(proxy, cancel).ConfigureAwait(false));

            var route = await link.Session.ReadRouteAsync(cancel).ConfigureAwait(false);
            var isSameExit = before.Exit == route.Exit;
            if (isSameExit || checks == MostChecks) return Of(seen, route, isSameExit);
            (before, seen) = (route, await CheckAsync(socksPort, cancel).ConfigureAwait(false));
        }
    }

    /// <summary>
    /// While a connection stands. A tunnel that nobody was certain of is looked at too: it can be fine by now, and if it does
    /// not carry, that must not be shown as a connection for ever.
    /// </summary>
    public async Task<Look> RunAgainAsync(Link link, int socksPort, CancellationToken cancel)
    {
        var look = await RunAsync(link, socksPort, seen: null, before: null, cancel).ConfigureAwait(false);
        if (look.Problem is null && cover.IsTunnelUncertain && await cover.CheckTunnelAsync(cancel).ConfigureAwait(false) is { } problem) throw new ReasonException(problem);
        return look;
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
                var route = await link.Session.ReadRouteAsync(cancel).ConfigureAwait(false);
                if (await cover.CheckTunnelAsync(cancel).ConfigureAwait(false) is { } problem) throw new ReasonException(problem);
                return await RunAsync(link, socksPort, seen, route, cancel).ConfigureAwait(false);
            }

            if (pushes == MostPushes) return new Look(seen.Problem, null, RouteInfo.Unknown, IsOnline: true);
            await engine.PushAsync(parts.Time, cancel).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Arti tells neither which relays a page has taken nor when it takes others. With the real one a browser often came out
    /// elsewhere right after the connect, and no address is better than a wrong one.
    /// </summary>
    private static Look Of(CheckResult seen, RouteInfo route, bool isSameExit)
    {
        var isLasting = isSameExit && route.Knowledge != RouteKnowledge.EngineDoesNotTell;
        return new Look(null, isLasting && seen.Exit is { } address ? new ExitInfo(address, route.Exit?.Country) : null, route, IsOnline: true, IsExitUncertain: !isSameExit);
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
