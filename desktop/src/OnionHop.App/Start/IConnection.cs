using System.Collections.Immutable;
using OnionHop.App.Home;
using OnionHop.Core.Bridges;
using OnionHop.Core.Bridges.Supply;
using OnionHop.Core.Bridges.Testing;
using OnionHop.Core.Connecting;
using OnionHop.Core.Relays;
using OnionHop.Tunnel;

namespace OnionHop.App.Start;

/// <summary>What the window needs from a connection. The tests have one that connects to nothing.</summary>
internal interface IConnection : IAsyncDisposable
{
    /// <summary>Comes on any thread.</summary>
    event Action<Snapshot>? Changed;

    Snapshot Current { get; }

    Task ConnectAsync(ConnectionRequest request);

    /// <summary>
    /// Changes a connection that stands or is on its way. Null: it is taken. Otherwise the connection goes on as before.
    /// </summary>
    Task<Reason?> ApplyAsync(ConnectionRequest request);

    /// <summary>New relays for new connections. <see cref="RouteNews.None"/>: there is no connection that could have any.</summary>
    /// <param name="app">Only for this program, which has a rule for Tor. All others keep their route and their open downloads. Null: for everything.</param>
    Task<RouteNews> TakeNewRouteAsync(AppMatcher? app = null);

    /// <summary>Asks at once which address websites see. The answer comes with the next state.</summary>
    Task LookAgainAsync();

    /// <summary>The relays that can be chosen, from the Tor that is connected. Null: there is none, or it does not tell.</summary>
    Task<RelayList?> ReadRelaysAsync(CancellationToken cancel);

    Task DisconnectAsync();

    /// <summary>Lets everything out again, past Tor, and disconnects for that. Null: nothing is blocked any more.</summary>
    Task<Reason?> ReleaseTrafficAsync();

    /// <summary>
    /// Lets nothing but Tor reach the internet, connected or not and also after a restart, until it is switched off again
    /// (#94). Only on Windows, and it asks the user. The state says whether it is on. Null: it is done.
    /// </summary>
    Task<Reason?> SetTorOnlyAsync(bool isOn, CancellationToken cancel);

    /// <summary>Where the user seems to be, by two letters. Null: nobody knows.</summary>
    /// <param name="chosen">The country in the settings, or null.</param>
    string? CountryOf(string? chosen);

    /// <summary>Asks Tor for bridges for this country. The next connect there has them.</summary>
    /// <param name="proxy">The one of the user.</param>
    /// <param name="country">See <see cref="CountryOf"/>.</param>
    /// <param name="cancel">Nobody wants them any more.</param>
    /// <returns>Null: refused, because the connection is just being made.</returns>
    Task<TorsAnswer?> AskTorForBridgesAsync(UpstreamProxy? proxy, string? country, CancellationToken cancel);

    /// <summary>Loads the public lists of bridges.</summary>
    /// <returns>Null: refused, because the connection is just being made.</returns>
    Task<LoadResult?> LoadNewListsAsync(UpstreamProxy? proxy, string? country, CancellationToken cancel);

    /// <summary>Whom a search for bridges that work here can ask, those that Tor gave the user first.</summary>
    /// <param name="country">See <see cref="CountryOf"/>.</param>
    ImmutableArray<BridgeLine> BridgesToSearch(string? country);

    /// <summary>Asks bridges whether they answer. That goes past Tor, also while connected.</summary>
    /// <param name="bridges">In the order in which they are asked.</param>
    /// <param name="limits">How much it may do.</param>
    /// <param name="proxy">The one of the user.</param>
    /// <param name="tell">Gets every bridge as soon as it is clear what it does. On any thread.</param>
    /// <param name="cancel">What was told until then counts.</param>
    Task<BridgeTestReport> TestBridgesAsync(IEnumerable<BridgeLine> bridges, TestLimits limits, UpstreamProxy? proxy, Action<TestedBridge> tell, CancellationToken cancel);

    /// <summary>Whether this desktop has a proxy setting that browsers follow.</summary>
    Task<bool> HasSystemProxyAsync();

    /// <summary>
    /// Once at the start: takes away a system proxy that an OnionHop has left behind that could not end properly, and looks
    /// whether a tunnel or a block has been left. Asks for no rights.
    /// </summary>
    /// <exception cref="IOException">The system does not let us.</exception>
    Task CleanUpAsync();

    /// <summary>Also takes away what is left of a tunnel, for which the system asks the user. Null: everything is as before.</summary>
    Task<Reason?> RepairAsync();
}
