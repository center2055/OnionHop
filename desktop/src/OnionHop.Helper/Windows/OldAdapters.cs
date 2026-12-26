using System.Net.NetworkInformation;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace OnionHop.Helper.Windows;

/// <summary>A network adapter that Windows knows. It may be gone for long.</summary>
internal sealed record KnownAdapter(string Name, string Device);

/// <summary>3.x gave its adapter another name at every connect, and some of them stayed.</summary>
internal static class OldAdapters
{
    private const string Prefix = "OnionHop";
    private const int LettersBehind = 4;

    /// <summary>The driver of these adapters. Other programs use it too, so the name has to fit as well.</summary>
    private const string Driver = @"SWD\Wintun\";

    private const string Networks = @"SYSTEM\CurrentControlSet\Control\Network\{4D36E972-E325-11CE-BFC1-08002BE10318}";
    private const string Devices = @"SYSTEM\CurrentControlSet\Enum\";

    [SupportedOSPlatform("windows")]
    public static IReadOnlyList<string> OnThisComputer() =>
        LeftBehind(Known(), [.. Present().Select(adapter => adapter.Name)]);

    /// <summary>
    /// .NET also names those that are gone and that Windows only remembers, some of them as "down" like an unplugged cable.
    /// What sets them apart is that they carry no IP any more.
    /// </summary>
    /// <exception cref="IOException">Windows does not name them, which can happen while one of them is just going away.</exception>
    public static IReadOnlyList<NetworkInterface> Present()
    {
        try
        {
            return [.. NetworkInterface.GetAllNetworkInterfaces().Where(adapter => adapter.Supports(NetworkInterfaceComponent.IPv4) || adapter.Supports(NetworkInterfaceComponent.IPv6))];
        }
        catch (NetworkInformationException error)
        {
            throw new IOException($"Windows does not name its network adapters: {error.Message}", error);
        }
    }

    /// <summary>Without those that are present: a 3.x may be connected right now.</summary>
    internal static IReadOnlyList<string> LeftBehind(IEnumerable<KnownAdapter> known, IReadOnlyCollection<string> present) =>
        [.. known.Where(adapter => IsOfOldVersion(adapter) && !present.Contains(adapter.Name)).Select(adapter => adapter.Device)];

    private static bool IsOfOldVersion(KnownAdapter adapter) =>
        adapter.Device.StartsWith(Driver, StringComparison.OrdinalIgnoreCase)
        && adapter.Name.StartsWith(Prefix, StringComparison.Ordinal)
        && adapter.Name.Length == Prefix.Length + LettersBehind
        && adapter.Name[Prefix.Length..].All(char.IsAsciiHexDigitLower);

    [SupportedOSPlatform("windows")]
    private static IEnumerable<KnownAdapter> Known()
    {
        using var networks = Registry.LocalMachine.OpenSubKey(Networks);
        foreach (var id in networks?.GetSubKeyNames() ?? [])
        {
            using var connection = networks!.OpenSubKey(id + @"\Connection");
            if (connection?.GetValue("Name") is not string name || connection.GetValue("PnpInstanceID") is not string device) continue;

            // The name stays in this list after the device was removed.
            using var there = Registry.LocalMachine.OpenSubKey(Devices + device);
            if (there is not null) yield return new KnownAdapter(name, device);
        }
    }
}
