using OnionHop.Core.Bridges;

namespace OnionHop.App.Bridges;

/// <summary>By what somebody knows a bridge again in a list: its address, or the website that it hides behind.</summary>
internal static class BridgeAddress
{
    public static string Of(BridgeLine bridge) => bridge.Transport switch
    {
        // The address in such a line is made up.
        Transport.WebTunnel => HostOf(Value(bridge, "url")),
        Transport.Snowflake or Transport.Meek => (Value(bridge, "fronts") ?? Value(bridge, "front"))?.Split(',')[0] ?? HostOf(Value(bridge, "url")),
        _ => null,
    } ?? PlaceOf(bridge);

    private static string PlaceOf(BridgeLine bridge) => bridge.Host.Contains(':', StringComparison.Ordinal) ? $"[{bridge.Host}]:{bridge.Port}" : $"{bridge.Host}:{bridge.Port}";

    private static string? HostOf(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var site) ? site.Host : null;

    private static string? Value(BridgeLine bridge, string key) => bridge.Args.FirstOrDefault(arg => arg.Key == key).Value;
}
