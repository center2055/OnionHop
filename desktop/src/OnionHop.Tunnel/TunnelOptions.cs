namespace OnionHop.Tunnel;

/// <summary>What some people have to change before the tunnel works on their computer (#31).</summary>
public sealed record TunnelOptions(
    // Null: the one that fits the system. On Windows it is always the same one.
    StackKind? Stack,
    // Null: the tunnel program decides.
    int? PacketSize,
    // Whether the tunnel gets an IPv6 address. Some computers refuse one (#81).
    bool Ipv6);

/// <summary>Who puts the packets of the tunnel together.</summary>
public enum StackKind
{
    System,

    /// <summary>The tunnel program itself. The other two hand TCP to the system, where firewalls such as ufw drop it (#97).</summary>
    Gvisor,

    Mixed,
}
