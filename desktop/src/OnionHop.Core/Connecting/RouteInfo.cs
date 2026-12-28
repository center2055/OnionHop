using OnionHop.Core.Bridges;

namespace OnionHop.Core.Connecting;

/// <summary>The relays of the connection. With a bridge, the bridge is the first hop. An engine with two hops has no middle one.</summary>
public sealed record RouteInfo(RouteKnowledge Knowledge, RelayHop? First, bool FirstIsBridge, RelayHop? Middle, RelayHop? Exit)
{
    public static RouteInfo Unknown { get; } = new(RouteKnowledge.Unknown, null, false, null, null);

    /// <summary>Its fingerprint. Private, so that it gets into no log and onto no screenshot.</summary>
    private string? Bridge { get; init; }

    /// <summary>Whether somebody knows which bridge is at its start.</summary>
    public bool KnowsBridge => Bridge is not null;

    /// <summary>The same with the bridge at its start.</summary>
    public RouteInfo Through(string fingerprint) => this with { Bridge = fingerprint };

    /// <summary>Whether this is the bridge at its start. False also if nobody knows it.</summary>
    public bool IsThrough(BridgeLine bridge) => Bridge is not null && string.Equals(Bridge, bridge.Fingerprint, StringComparison.OrdinalIgnoreCase);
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
