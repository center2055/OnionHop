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
        var isKde = (desktop ?? "").Split(':').Contains("KDE", StringComparer.OrdinalIgnoreCase);
        return
        [
            new ProxyPlace(new KdeProxyStore(tools), isKde ? PlaceRole.Decides : PlaceRole.OnlyCleanedUp),
            new ProxyPlace(new GnomeProxyStore(tools), isKde ? PlaceRole.AlsoSet : PlaceRole.Decides),
        ];
    }
}
