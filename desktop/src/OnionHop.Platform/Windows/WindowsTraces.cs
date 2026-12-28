using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security;
using Microsoft.Win32;
using OnionHop.Core;
using OnionHop.Core.Computer;
using OnionHop.Tunnel;

namespace OnionHop.Platform.Windows;

/// <summary>
/// What a tunnel leaves when its helper is ended by force: rules in the firewall, one of which keeps computers at home from
/// finding each other by name, and the block. All of it can be seen by everybody.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsTraces
{
    private const string Rules = @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules";

    public static HelperTraces Look()
    {
        var none = HelperTraces.None with { TorOnly = TorOnlyMode.Read() };
        try
        {
            // The helper of an app that was killed a moment ago can still be there, and its block stays when it has ended.
            using var block = Registry.LocalMachine.OpenSubKey(BlockSign.Key);
            var seen = none with { IsBlocked = block is not null, BlocksOnlyApps = block?.GetValue(BlockSign.OnlyApps) is 1 };

            // Then the rules belong to a tunnel that stands, such as that of another user. The adapter does not tell: Windows
            // still shows it for a while after everything has ended.
            if (Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ProtectedFolders.HelperName)).Length > 0) return seen;
            using var rules = Registry.LocalMachine.OpenSubKey(Rules);
            return seen with { NeedsRepair = rules is not null && rules.GetValueNames().Any(name => IsOurs(rules.GetValue(name) as string)) };
        }
        catch (Exception error) when (error is IOException or SecurityException or UnauthorizedAccessException)
        {
            return none;
        }
    }

    /// <summary>Such as "v2.33|Action=Block|Active=TRUE|Dir=Out|Protocol=17|RPort=5353|Name=OnionHop tunnel|".</summary>
    internal static bool IsOurs(string? rule) => rule?.Contains($"|Name={Contracts.WindowsHelper.FirewallRule}|", StringComparison.Ordinal) == true;
}
