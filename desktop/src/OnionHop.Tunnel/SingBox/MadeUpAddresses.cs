using System.Globalization;

namespace OnionHop.Tunnel.SingBox;

/// <summary>
/// The addresses that exist only inside the tunnel. Programs get a made-up one for every name, so that the tunnel knows the
/// name when they connect, and nobody has to be asked for the real address.
/// </summary>
internal static class MadeUpAddresses
{
    public const string Tunnel4 = "198.19.255.1/30";
    public const string Tunnel6 = "fdfe:dcba:9876::1/126";

    /// <summary>The next address after the tunnel's own is its DNS server.</summary>
    public static IReadOnlyList<string> TunnelRanges { get; } = ["198.19.255.0/30", "fdfe:dcba:9876::/126"];

    /// <summary>Everything that any start of OnionHop ever gives out.</summary>
    public static IReadOnlyList<string> AllRanges { get; } = ["198.18.0.0/15", "fd6f:6e69:6f6e::/48"];

    /// <summary>Seven ranges of 16,384 addresses. The eighth would hold the tunnel's own address.</summary>
    public static string Range4(byte epoch) => string.Create(CultureInfo.InvariantCulture, $"198.{18 + epoch / 4}.{epoch % 4 * 64}.0/18");

    public static string Range6(byte epoch) => string.Create(CultureInfo.InvariantCulture, $"fd6f:6e69:6f6e:{epoch}::/64");
}
