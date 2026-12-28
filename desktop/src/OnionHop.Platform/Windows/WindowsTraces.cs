using System.Diagnostics;
using System.Net.NetworkInformation;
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
    private const int PortForNames = 53;
    private const string NameRules = @"SYSTEM\CurrentControlSet\Services\Dnscache\Parameters\DnsPolicyConfig";
    private const string Rules = @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules";

    /// <summary>Of a 3.x that is open nothing is left behind, whatever stands there.</summary>
    public static HelperTraces Look() =>
        Of(ReadSign, HasRules, HasHelper(), TorOnlyMode.Read()) with { HasOldVersionLeft = Try(() => HasRuleOf(IsBlockOf3x) || HasNamesOf3x()) && !OldVersion.IsOpen() };

    /// <summary>What cannot be read must not hide the rest: without the button for its block a computer stays offline.</summary>
    /// <param name="sign">See <see cref="BlockSign.OnlyApps"/>. Null: there is none.</param>
    /// <param name="hasRules">Whether there are rules of a tunnel.</param>
    /// <param name="isAtWork">
    /// Then the rules belong to a tunnel that stands, such as that of another user. The adapter does not tell: Windows still
    /// shows it for a while after everything has ended.
    /// </param>
    /// <param name="torOnly">Is passed on.</param>
    internal static HelperTraces Of(Func<int?> sign, Func<bool> hasRules, bool isAtWork, TorOnlyState torOnly)
    {
        var block = Try(sign);
        return new(NeedsRepair: !isAtWork && Try(hasRules), IsBlocked: block is not null, BlocksOnlyApps: block == 1, torOnly) { IsAtWork = isAtWork };
    }

    /// <summary>The helper of an app that was killed a moment ago can still be there, and its block stays when it has ended.</summary>
    private static int? ReadSign()
    {
        using var block = Registry.LocalMachine.OpenSubKey(BlockSign.Key);
        return block is null ? null : block.GetValue(BlockSign.OnlyApps) as int? ?? 0;
    }

    private static bool HasHelper() => Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ProtectedFolders.HelperName)).Length > 0;

    private static bool HasRules() => HasRuleOf(IsOurs);

    private static bool HasRuleOf(Func<string?, bool> isMeant)
    {
        using var rules = Registry.LocalMachine.OpenSubKey(Rules);
        return rules is not null && rules.GetValueNames().Any(name => isMeant(rules.GetValue(name) as string));
    }

    /// <summary>
    /// Windows asks a 3.x that is gone for every name then, and no program finds one. If something answers there, another user
    /// is connected with 3.x.
    /// </summary>
    private static bool HasNamesOf3x()
    {
        using var rules = Registry.LocalMachine.OpenSubKey(NameRules);
        return rules is not null && rules.GetSubKeyNames().Any(name =>
        {
            using var rule = rules.OpenSubKey(name);
            return rule?.GetValue("Comment") as string == Contracts.OldVersion.DnsRuleComment && !IsAnswering(rule.GetValue("GenericDNSServers") as string);
        });
    }

    private static bool IsAnswering(string? address) =>
        IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners().Any(listener => listener.Port == PortForNames && listener.Address.ToString() == address);

    private static T? Try<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception error) when (error is IOException or SecurityException or UnauthorizedAccessException or NetworkInformationException)
        {
            return default;
        }
    }

    /// <summary>Such as "v2.33|Action=Block|Active=TRUE|Dir=Out|Protocol=17|RPort=5353|Name=OnionHop tunnel|".</summary>
    internal static bool IsOurs(string? rule) => HasName(rule, Contracts.WindowsHelper.FirewallRule);

    internal static bool IsBlockOf3x(string? rule) => HasName(rule, Contracts.OldVersion.KillSwitchRule);

    private static bool HasName(string? rule, string name) => rule?.Contains($"|Name={name}|", StringComparison.Ordinal) == true;
}
