using System.Collections.Immutable;
using OnionHop.Platform.Proxy;

namespace OnionHop.Platform.Linux;

/// <summary>
/// Linux has no proxy setting of its own, but the desktops have. GNOME's is read by most programs on most desktops. KDE has
/// another one, which Chrome and the programs of KDE read there, while Firefox reads GNOME's also on KDE.
/// </summary>
internal static class LinuxDesktops
{
    /// <param name="tools">Runs the programs of the desktops.</param>
    /// <param name="desktop">What the session says about itself, such as ubuntu:GNOME. Null outside of one.</param>
    public static ImmutableArray<ProxyPlace> Places(IToolRunner tools, string? desktop)
    {
        var (kde, gnome) = (new KdeProxyStore(tools), new GnomeProxyStore(tools));
        return (desktop ?? "").Split(':').Contains("KDE", StringComparer.OrdinalIgnoreCase)
            ? [new ProxyPlace(kde, PlaceRole.Decides), new ProxyPlace(gnome, PlaceRole.AlsoSet)]
            : [new ProxyPlace(gnome, PlaceRole.Decides), new ProxyPlace(kde, PlaceRole.OnlyCleanedUp)];
    }
}
