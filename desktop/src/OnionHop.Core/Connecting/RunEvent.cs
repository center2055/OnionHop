namespace OnionHop.Core.Connecting;

/// <summary>
/// What a running connection hears from outside. All of it goes through one queue, so nothing overtakes anything. A question
/// that is still open when the run is over is answered by <see cref="ConnectionService"/>.
/// </summary>
internal abstract record RunEvent
{
    private RunEvent() { }

    /// <summary>The user has other wishes. The answer is null if they are taken, or why everything stays as it is.</summary>
    public sealed record Change(ConnectionRequest Request, TaskCompletionSource<Reason?> Answer) : RunEvent;

    /// <summary>The question for admin rights that <see cref="WishForRights"/> has asked is over.</summary>
    public sealed record RightsAnswered : RunEvent;

    /// <param name="App">Null: for everything.</param>
    /// <param name="Answer">What became of it.</param>
    public sealed record NewRoute(Tunnel.AppMatcher? App, TaskCompletionSource<NewRouteResult> Answer) : RunEvent;

    /// <summary>The user wants to know where websites see them now.</summary>
    public sealed record LookAgain : RunEvent;

    /// <summary>Another cable, Wi-Fi or VPN, or none any more.</summary>
    public sealed record NetworkChanged : RunEvent;

    /// <summary>The tunnel program has ended and is being started again. Until then Tor is paused.</summary>
    public sealed record TunnelAway : RunEvent;

    /// <summary>The tunnel program had ended and runs again.</summary>
    public sealed record TunnelBack : RunEvent;

    /// <summary>The helper has given up on the tunnel, or is gone itself.</summary>
    public sealed record TunnelLost(Reason Why) : RunEvent;
}

/// <summary>What became of the wish for a new route.</summary>
public abstract record NewRouteResult
{
    private NewRouteResult() { }

    /// <summary>New connections go over other relays.</summary>
    public sealed record Taken : NewRouteResult;

    /// <summary>Tor takes one every ten seconds at most, however many buttons there are.</summary>
    public sealed record TooSoon(TimeSpan Wait) : NewRouteResult;

    public sealed record NotConnected : NewRouteResult;

    /// <summary>The engine cannot do it, or this program does not go through Tor.</summary>
    public sealed record NotPossible(Reason? Why) : NewRouteResult;
}
