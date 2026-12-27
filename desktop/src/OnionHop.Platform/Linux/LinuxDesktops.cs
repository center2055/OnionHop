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
    /// <param name="environment">Gives what the session says about itself.</param>
    public static ImmutableArray<ProxyPlace> Places(IToolRunner tools, Func<string, string?> environment)
    {
        var (kde, gnome) = (new KdeProxyStore(tools), new GnomeProxyStore(tools));

        // Such as ubuntu:GNOME.
        var desktop = environment("XDG_CURRENT_DESKTOP") ?? "";
        if (desktop.Split(':').Contains("KDE", StringComparer.OrdinalIgnoreCase))
        {
            return [new ProxyPlace(kde, PlaceRole.Decides), new ProxyPlace(gnome, PlaceRole.AlsoSet)];
        }

        // A server or a service can have the programs of GNOME too, but there nobody follows what they set.
        var hasScreen = desktop.Length > 0 || environment("DISPLAY") is { Length: > 0 } || environment("WAYLAND_DISPLAY") is { Length: > 0 };
        return [new ProxyPlace(gnome, hasScreen ? PlaceRole.Decides : PlaceRole.OnlyCleanedUp), new ProxyPlace(kde, PlaceRole.OnlyCleanedUp)];
    }
}
