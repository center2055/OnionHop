using System.Collections.Immutable;
using System.ComponentModel;
using System.Diagnostics;
using OnionHop.Core.Runtime;

namespace OnionHop.Platform;

/// <summary>The settings of the system that only the user can change.</summary>
public enum SystemPage
{
    Network,
    Clock,
}

/// <summary>Opens something outside of OnionHop, with the program that the system has for it.</summary>
public static class SystemPages
{
    /// <summary>False: this system has no program for it that we know.</summary>
    public static bool Open(SystemPage page) =>
        Commands(Systems.Current, page, Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP")).Any(command => Start(command.Program, command.Argument));

    /// <summary>In the browser of the user.</summary>
    public static bool Open(Uri website) => website.Scheme == Uri.UriSchemeHttps && Commands(Systems.Current, website.AbsoluteUri).Any(command => Start(command.Program, command.Argument));

    /// <summary>The first one that is there is taken.</summary>
    internal static ImmutableArray<(string Program, string? Argument)> Commands(SystemKind system, SystemPage page, string? desktop) => (system, page) switch
    {
        (SystemKind.Windows, SystemPage.Network) => Commands(system, "ms-settings:network-status"),
        (SystemKind.Windows, _) => Commands(system, "ms-settings:dateandtime"),
        (SystemKind.MacOS, SystemPage.Network) => Commands(system, "x-apple.systempreferences:com.apple.Network-Settings.extension"),
        (SystemKind.MacOS, _) => Commands(system, "x-apple.systempreferences:com.apple.Date-Time-Settings.extension"),
        _ when desktop?.Contains("KDE", StringComparison.OrdinalIgnoreCase) == true => [("systemsettings", page == SystemPage.Network ? "kcm_networkmanagement" : "kcm_clock")],
        (_, SystemPage.Network) => [("gnome-control-center", "network"), ("cinnamon-settings", "network"), ("nm-connection-editor", null)],
        _ => [("gnome-control-center", "datetime"), ("cinnamon-settings", "calendar"), ("xfce4-settings-manager", null)],
    };

    private static ImmutableArray<(string Program, string? Argument)> Commands(SystemKind system, string address) => system switch
    {
        SystemKind.Windows => [(address, null)],
        SystemKind.MacOS => [("/usr/bin/open", address)],
        _ => [("xdg-open", address)],
    };

    private static bool Start(string program, string? argument)
    {
        // Only the shell of Windows opens an address. Elsewhere .NET would hand it on in ways of its own.
        var start = new ProcessStartInfo(program) { UseShellExecute = OperatingSystem.IsWindows() };
        if (argument is not null) start.ArgumentList.Add(argument);
        try
        {
            using var _ = Process.Start(start);
            return true;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }
}
