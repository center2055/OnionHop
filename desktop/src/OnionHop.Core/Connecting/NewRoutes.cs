using OnionHop.Core.Covering;
using OnionHop.Tunnel;

namespace OnionHop.Core.Connecting;

/// <summary>New relays for new connections, on a wish of the user.</summary>
internal sealed class NewRoutes(EngineSlot engine, Cover cover, TimeProvider time)
{
    /// <summary>Tor itself does not take more.</summary>
    private static readonly TimeSpan Between = TimeSpan.FromSeconds(10);

    private long? _last;

    /// <param name="app">Null: for everything.</param>
    /// <param name="cancel">Ends the question to Tor.</param>
    public async Task<NewRouteResult> TakeAsync(AppMatcher? app, CancellationToken cancel)
    {
        if (engine.Session is not { } session) return new NewRouteResult.NotConnected();
        if (app is not null)
        {
            // Only a program with circuits of its own can get new ones without all others losing theirs.
            var rule = cover.TunnelPlan?.Apps.FirstOrDefault(rule => rule.Matcher == app && rule.Path == TrafficPath.Tor);
            if (rule?.RouteToken is not { } login) return new NewRouteResult.NotPossible(null);
            return Answer(await session.TakeNewRouteOfAsync(login, cancel).ConfigureAwait(false));
        }

        if (_last is { } last && Between - time.GetElapsedTime(last) is var wait && wait > TimeSpan.Zero) return new NewRouteResult.TooSoon(wait);
        var answer = Answer(await session.TakeNewRouteAsync(cancel).ConfigureAwait(false));

        // The tunnel keeps one connection for all questions for names. Tor would leave it at the old relays.
        if (answer is NewRouteResult.Taken && cover.TunnelPlan is not null) await session.TakeNewRouteOfAsync(TunnelLogins.ForNames, cancel).ConfigureAwait(false);
        if (answer is NewRouteResult.Taken) _last = time.GetTimestamp();
        return answer;
    }

    private static NewRouteResult Answer(Reason? refusal) => refusal is null ? new NewRouteResult.Taken() : new NewRouteResult.NotPossible(refusal);
}
