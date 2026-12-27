using System.Net.NetworkInformation;
using System.Runtime.Versioning;
using System.Security;
using Microsoft.Win32;
using OnionHop.Core;

namespace OnionHop.Platform.Windows;

/// <summary>
/// What a tunnel leaves when its helper is ended by force: rules in the firewall, one of which keeps computers at home from
/// finding each other by name. The list of rules can be read by everybody.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsLeftovers
{
    private const string Rules = @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules";

    public static bool AreThere()
    {
        // With an adapter it is a tunnel that stands, such as that of another user.
        if (NetworkInterface.GetAllNetworkInterfaces().Any(adapter => adapter.Name == Contracts.TunnelAdapter.Name)) return false;
        try
        {
            using var rules = Registry.LocalMachine.OpenSubKey(Rules);
            return rules is not null && rules.GetValueNames().Any(name => IsOurs(rules.GetValue(name) as string));
        }
        catch (Exception error) when (error is IOException or SecurityException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Such as "v2.33|Action=Block|Active=TRUE|Dir=Out|Protocol=17|RPort=5353|Name=OnionHop tunnel|".</summary>
    internal static bool IsOurs(string? rule) => rule?.Contains($"|Name={Contracts.WindowsHelper.FirewallRule}|", StringComparison.Ordinal) == true;
}
