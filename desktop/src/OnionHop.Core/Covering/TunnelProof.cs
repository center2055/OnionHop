using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Engines;
using OnionHop.Core.Net;
using OnionHop.Tunnel;

namespace OnionHop.Core.Covering;

/// <summary>
/// Whether a page really comes through the tunnel. It is opened as any other program would do it, with a new connection: a
/// program that was online before can still go past the tunnel (#83).
/// </summary>
/// <param name="ask">Opens the page.</param>
/// <param name="time">The clock.</param>
/// <param name="log">Gets why a try has failed.</param>
internal sealed class TunnelProof(Func<WebWay, WebQuestion, CancellationToken, Task<WebAnswer>> ask, TimeProvider time, Action<string> log)
{
    internal const int MostTries = 3;

    private const int LargestPage = 1024 * 1024;

    /// <summary>What the site always says, so that no login page of a hotel passes for it.</summary>
    private const string OnThePage = "Tor Project";

    /// <summary>In this time Tor takes a request that hangs to other relays once or twice.</summary>
    internal static readonly TimeSpan TimeForTry = TimeSpan.FromSeconds(20);

    /// <summary>
    /// All tries together take longer than a system keeps a made-up address, or one from before the last start of the tunnel
    /// program would fail them all.
    /// </summary>
    internal static readonly TimeSpan Pause = TimeSpan.FromSeconds(3);

    /// <returns>
    /// If the request has arrived in Tor and no page came, the site can be the reason, so that is not certain. An engine that
    /// tells of no requests leaves only the page, and without one it is a no.
    /// </returns>
    public async Task<TunnelCarrying> RunAsync(RoutingPlan plan, ITorSession? tor, CancellationToken cancel)
    {
        var before = tor?.CountRequestsOf(plan.Check.RouteToken);
        for (var tries = 1; ; tries++)
        {
            var answer = await TryAsync(plan, cancel).ConfigureAwait(false);
            if (answer == TunnelCarrying.Yes && tor?.CountRequestsOf(plan.Check.RouteToken) is { } seen && seen == before)
            {
                // Other programs that make tunnels use the same range of made-up addresses.
                log("The page for the check of the tunnel came on another way than through Tor");
                answer = null;
            }

            if (answer is not null) return answer.Value;
            if (tries == MostTries) return tor?.CountRequestsOf(plan.Check.RouteToken) > before ? TunnelCarrying.NotSure : TunnelCarrying.No;
            await Task.Delay(Pause, time, cancel).ConfigureAwait(false);
        }
    }

    /// <summary>Null: no page, for a reason that can pass.</summary>
    private async Task<TunnelCarrying?> TryAsync(RoutingPlan plan, CancellationToken cancel)
    {
        try
        {
            var question = new WebQuestion(new Uri($"https://{plan.Check.Name}:{plan.Check.Port}/")) { MostBytes = LargestPage, Limit = TimeForTry };
            var page = await ask(new WebWay.IntoTunnel(PublicInternet.IsMadeUp), question, cancel).ConfigureAwait(false);
            if (page.Text.Contains(OnThePage, StringComparison.Ordinal)) return TunnelCarrying.Yes;
            log("The check of the tunnel got another page");
        }
        catch (WebFailure error)
        {
            log($"The check of the tunnel got no page: {error.Message}");
        }
        catch (ReasonException error)
        {
            // Asked again it would be the same: the system does not ask the tunnel.
            log($"The check of the tunnel: {error.Reason}");
            return TunnelCarrying.No;
        }

        return null;
    }
}
