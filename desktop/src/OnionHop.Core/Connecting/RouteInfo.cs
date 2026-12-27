namespace OnionHop.Core.Connecting;

/// <summary>The relays of the connection. With a bridge, the bridge is the first hop. An engine with two hops has no middle one.</summary>
public sealed record RouteInfo(RouteKnowledge Knowledge, RelayHop? First, bool FirstIsBridge, RelayHop? Middle, RelayHop? Exit)
{
    public static RouteInfo Unknown { get; } = new(RouteKnowledge.Unknown, null, false, null, null);
}

public enum RouteKnowledge
{
    Unknown,
    Known,
    EngineDoesNotTell,
}

/// <summary>Null is what nobody knows: Tor does not tell in which country a bridge is.</summary>
public sealed record RelayHop(string? Name, string? Country)
{
    /// <summary>Many relays can have the same name, and then these are not equal.</summary>
    internal string? Fingerprint { get; init; }
}
