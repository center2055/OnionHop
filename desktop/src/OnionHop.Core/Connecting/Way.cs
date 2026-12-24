using OnionHop.Core.Bridges;

namespace OnionHop.Core.Connecting;

/// <summary>One way into the Tor network, as it is tried and shown.</summary>
public sealed record Way(Transport Transport, BridgeOrigin Origin, bool ViaAmpCache = false)
{
    public static Way Direct { get; } = new(Transport.Direct, BridgeOrigin.None);
}
