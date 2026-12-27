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
    private const int MostTries = 3, LargestPage = 1024 * 1024;

    /// <summary>What the site always says, so that no login page of a hotel passes for it.</summary>
    private const string OnThePage = "Tor Project";

    /// <summary>In this time Tor takes a request that hangs to other relays once or twice.</summary>
    internal static readonly TimeSpan TimeForTry = TimeSpan.FromSeconds(20);

    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(1);

    /// <returns>"No" and "yes" only when it is certain. If the request has arrived in Tor and no page came, the site can be the reason.</returns>
    public async Task<TunnelCarrying> RunAsync(RoutingPlan plan, ITorSession? tor, CancellationToken cancel)
    {
        var before = tor?.CountRequestsOf(plan.Check.RouteToken);
        for (var tries = 1; ; tries++)
        {
            if (await TryAsync(plan, cancel).ConfigureAwait(false) is { } answer) return answer;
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
            var page = await ask(new WebWay.IntoTunnel(plan.IsMadeUp), question, cancel).ConfigureAwait(false);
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
