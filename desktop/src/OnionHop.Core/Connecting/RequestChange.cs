namespace OnionHop.Core.Connecting;

/// <summary>What a new request means for a connection that stands.</summary>
/// <param name="Engine">Tor has to start again.</param>
/// <param name="Exit">Only another exit is wanted, which Tor takes while it runs.</param>
/// <param name="Cover">Something else goes through Tor than before, or by other ports.</param>
/// <param name="Tunnel">The tunnel needs another plan. It also has to know the servers that Tor itself talks to.</param>
internal sealed record RequestChange(bool Engine, bool Exit, bool Cover, bool Tunnel)
{
    public static RequestChange Between(ConnectionRequest old, ConnectionRequest now)
    {
        var way = old.UpstreamProxy != now.UpstreamProxy || !AreEqual(old.Bridges, now.Bridges) || old.Expert.SocksPort != now.Expert.SocksPort;
        var rules = !AreEqual(old.Coverage, now.Coverage) || old.Block != now.Block || !old.Sites.SequenceEqual(now.Sites)
            || old.AllowHomeNetwork != now.AllowHomeNetwork || old.Expert.Tunnel != now.Expert.Tunnel
            || !old.Expert.OwnEndings.SequenceEqual(now.Expert.OwnEndings);
        return new RequestChange(
            Engine: way || old.Engine != now.Engine || old.Share != now.Share || old.Route.First != now.Route.First || !AreEqual(old.Expert.Tor, now.Expert.Tor),
            Exit: old.Route.Exit != now.Route.Exit,
            Cover: rules || old.Expert.HttpPort != now.Expert.HttpPort,
            Tunnel: rules || way);
    }

    // A list inside a record is compared by its place in memory, so these are compared one by one.
    private static bool AreEqual(BridgeChoice a, BridgeChoice b) =>
        a.Own.SequenceEqual(b.Own) && a.Fronts.SequenceEqual(b.Fronts) && a with { Own = b.Own, Fronts = b.Fronts } == b;

    private static bool AreEqual(TorOptions a, TorOptions b) => a.AllowedPorts.SequenceEqual(b.AllowedPorts) && a with { AllowedPorts = b.AllowedPorts } == b;

    private static bool AreEqual(Coverage a, Coverage b) => (a, b) switch
    {
        (Coverage.SomeApps x, Coverage.SomeApps y) => x.Apps.SequenceEqual(y.Apps),
        (Coverage.WholeComputer x, Coverage.WholeComputer y) => x.Apps.SequenceEqual(y.Apps),
        _ => a == b,
    };
}
