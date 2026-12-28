using System.Runtime.Versioning;
using System.Security;
using Microsoft.Win32;

namespace OnionHop.Tunnel;

/// <summary>What the Windows firewall does right now. Nothing remembers it, because the user can change the firewall himself.</summary>
public enum TorOnlyState
{
    Off,

    /// <summary>Only Tor's programs reach the internet, also after a restart.</summary>
    On,

    /// <summary>It was switched on, but by now the firewall lets other programs out.</summary>
    Damaged,
}

/// <summary>
/// Tor-only mode of 3.12 (#94). Its rules and its file have the names of 3.x, so that both undo what the other has switched on.
/// </summary>
public static class TorOnlyMode
{
    public const string RuleGroup = "OnionHop Tor-only mode";

    /// <summary>In front of the name of each rule.</summary>
    public const string RuleNamePrefix = "OnionHop Tor-only mode: ";

    /// <summary>Below %ProgramData%.</summary>
    public const string StateFile = @"OnionHop\tor-only-mode.json";

    private const string Firewall = @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy";

    /// <summary>What an administrator of a company sets counts more.</summary>
    private const string Policy = @"SOFTWARE\Policies\Microsoft\WindowsFirewall";

    /// <summary>So Windows calls the profiles for the network of a company, a private one and a public one.</summary>
    private static readonly IReadOnlyList<string> Profiles = ["DomainProfile", "StandardProfile", "PublicProfile"];

    /// <summary>Everybody may read this, and it takes a moment only. Nothing is changed.</summary>
    [SupportedOSPlatform("windows")]
    public static TorOnlyState Read()
    {
        var hasFile = File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), StateFile));
        try
        {
            return StateOf(hasFile, Profiles.All(profile => LetsNobodyOut(ValueOf(profile, "EnableFirewall"), ValueOf(profile, "DefaultOutboundAction"))));
        }
        catch (Exception error) when (error is IOException or SecurityException or UnauthorizedAccessException)
        {
            // Nobody can say then that it holds.
            return StateOf(hasFile, letsNobodyOut: false);
        }
    }

    /// <summary>Somebody can have set his firewall to this by himself, so without the file it is not ours.</summary>
    internal static TorOnlyState StateOf(bool hasFile, bool letsNobodyOut) => (hasFile, letsNobodyOut) switch
    {
        (false, _) => TorOnlyState.Off,
        (true, true) => TorOnlyState.On,
        (true, false) => TorOnlyState.Damaged,
    };

    /// <summary>A value that is not there means that the firewall is on, and that it lets everybody out.</summary>
    internal static bool LetsNobodyOut(int? isOn, int? outbound) => isOn != 0 && outbound == 1;

    [SupportedOSPlatform("windows")]
    private static int? ValueOf(string profile, string name) => Read(Policy, profile, name) ?? Read(Firewall, profile, name);

    [SupportedOSPlatform("windows")]
    private static int? Read(string place, string profile, string name)
    {
        using var key = Registry.LocalMachine.OpenSubKey($@"{place}\{profile}");
        return key?.GetValue(name) as int?;
    }
}
