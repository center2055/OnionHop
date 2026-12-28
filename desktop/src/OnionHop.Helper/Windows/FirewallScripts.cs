using OnionHop.Tunnel;

namespace OnionHop.Helper.Windows;

/// <summary>
/// What Windows PowerShell is told about the firewall. The rules are those of 3.13, one by one, so that each version can take
/// away what the other has made (#94).
/// </summary>
internal static class FirewallScripts
{
    public const string Profile = "PROFILE ", LetOut = "RULE ", Open = "OPEN ", Stuck = "STUCK ", Count = "COUNT ";

    public const string TunnelRule = TorOnlyMode.RuleNamePrefix + "TUN adapter";

    /// <summary>The kinds of networks, in the words of the record.</summary>
    private static readonly IReadOnlyList<string> Networks = ["Domain", "Private", "Public"];

    private const string Group = $"$group = '{TorOnlyMode.RuleGroup}'";
    private const string RemoveRules = "Get-NetFirewallRule -Group $group -ErrorAction SilentlyContinue | Remove-NetFirewallRule";

    /// <summary>A rule that is refused names itself.</summary>
    private const string Allow = """
        function Allow([hashtable]$rule) {
          try { New-NetFirewallRule -Group $group -Direction Outbound -Action Allow -Profile Any @rule | Out-Null }
          catch { throw ('rule ''' + $rule.DisplayName + ''': ' + $_.Exception.Message) }
        }
        """;

    /// <summary>
    /// A 3.x that crashed leaves a rule that lets no program out, or sends every name to its Tor, which is gone. The tasks
    /// would remove both at the next start of the computer.
    /// </summary>
    public const string RemoveRulesOf3x = """
        Get-NetFirewallRule -DisplayName 'OnionHop KillSwitch Emergency Block' -ErrorAction SilentlyContinue | Remove-NetFirewallRule
        Get-DnsClientNrptRule | Where-Object { $_.Comment -eq 'OnionHopV3-OnionDnsProxy' } | Remove-DnsClientNrptRule -Force
        Get-ScheduledTask -TaskName 'OnionHop KillSwitch Cleanup', 'OnionHop DNS Cleanup' -ErrorAction SilentlyContinue | Unregister-ScheduledTask -Confirm:$false
        Clear-DnsClientCache
        """;

    /// <summary>
    /// Besides Tor: names, because the bridge programs look up their fronts, then the address of this computer and its
    /// neighbours. The own network stays open as in 3.13. This computer itself is never filtered, and a rule that names it is
    /// refused.
    /// </summary>
    private const string RulesOfComputer = $"""
        $host1 = Join-Path $env:SystemRoot 'System32\svchost.exe'
        Allow @{"{"} DisplayName = '{TorOnlyMode.RuleNamePrefix}DNS lookups (UDP)'; Program = $host1; Service = 'Dnscache'; Protocol = 'UDP'; RemotePort = '53' {"}"}
        Allow @{"{"} DisplayName = '{TorOnlyMode.RuleNamePrefix}DNS lookups (TCP)'; Program = $host1; Service = 'Dnscache'; Protocol = 'TCP'; RemotePort = @('53', '853', '443') {"}"}
        Allow @{"{"} DisplayName = '{TorOnlyMode.RuleNamePrefix}DHCP'; Program = $host1; Service = 'Dhcp'; Protocol = 'UDP'; LocalPort = '68'; RemotePort = '67' {"}"}
        Allow @{"{"} DisplayName = '{TorOnlyMode.RuleNamePrefix}DHCPv6'; Program = $host1; Service = 'Dhcp'; Protocol = 'UDP'; LocalPort = '546'; RemotePort = '547' {"}"}
        Allow @{"{"} DisplayName = '{TorOnlyMode.RuleNamePrefix}IPv6 neighbor discovery'; Protocol = 'ICMPv6'; IcmpType = @('133', '135', '136', '143') {"}"}
        Allow @{"{"} DisplayName = '{TorOnlyMode.RuleNamePrefix}local network'; RemoteAddress = @('LocalSubnet', 'fe80::/10', '224.0.0.0/4', 'ff00::/8') {"}"}
        """;

    /// <summary>The active store says what counts, the persistent one what this computer itself has set.</summary>
    public static string Ask() => $$"""
        {{Group}}
        $isOn = @{}
        Get-NetFirewallProfile -PolicyStore ActiveStore | ForEach-Object { $isOn[[string]$_.Name] = ([string]$_.Enabled -eq 'True') }
        Get-NetFirewallProfile -PolicyStore PersistentStore | ForEach-Object { '{{Profile}}' + $_.Name + ' ' + $isOn[[string]$_.Name] + ' ' + $_.DefaultOutboundAction }
        Get-NetFirewallRule -PolicyStore PersistentStore -Direction Outbound -Action Allow -Enabled True -ErrorAction SilentlyContinue | Where-Object { $_.Group -ne $group } | ForEach-Object { '{{LetOut}}' + $_.Name }
        """;

    /// <summary>With the adapter of a tunnel that stands already.</summary>
    public static string AllowOnly(IReadOnlyList<string> programs) => $$"""
        {{Group}}
        {{Allow}}
        {{RemoveRules}}
        foreach ($program in {{List(programs)}}) { Allow @{ DisplayName = '{{TorOnlyMode.RuleNamePrefix}}' + (Split-Path $program -Leaf); Program = $program } }
        {{RulesOfComputer}}
        Get-NetAdapter -IncludeHidden -ErrorAction SilentlyContinue | Where-Object { $_.Name -like 'OnionHop*' -and $_.Status -eq 'Up' } | ForEach-Object { Allow @{ DisplayName = '{{TunnelRule}}'; InterfaceAlias = $_.Name } }
        """;

    public static string AllowTunnel(IReadOnlyList<string> programs, string adapter) => $$"""
        {{Group}}
        {{Allow}}
        $known = @(Get-NetFirewallRule -Group $group -ErrorAction SilentlyContinue | Get-NetFirewallApplicationFilter | ForEach-Object { $_.Program })
        foreach ($program in {{List(programs)}}) { if ($known -notcontains $program) { Allow @{ DisplayName = '{{TorOnlyMode.RuleNamePrefix}}' + (Split-Path $program -Leaf); Program = $program } } }
        Get-NetFirewallRule -DisplayName '{{TunnelRule}}' -ErrorAction SilentlyContinue | Remove-NetFirewallRule
        Allow @{ DisplayName = '{{TunnelRule}}'; InterfaceAlias = {{Quoted(adapter)}} }
        """;

    /// <summary>One at a time: a rule that is gone by now does not matter, and one that does not follow stops no other and is told.</summary>
    public static string Switch(IReadOnlyList<string> rules, bool on) => $$"""
        foreach ($name in {{List(rules)}}) {
          try { {{(on ? "Enable" : "Disable")}}-NetFirewallRule -PolicyStore PersistentStore -Name $name -ErrorAction Stop }
          catch { if ($_.CategoryInfo.Category -ne 'ObjectNotFound') { "{{Stuck}}${name}: $($_.Exception.Message)" } }
        }
        """;

    /// <summary>Says where it is open all the same, because somebody else decides about this firewall.</summary>
    public static string Close() => $$"""
        Set-NetFirewallProfile -PolicyStore PersistentStore -Profile {{string.Join(", ", Networks)}} -DefaultOutboundAction Block
        Get-NetFirewallProfile -PolicyStore ActiveStore | Where-Object { [string]$_.DefaultOutboundAction -ne 'Block' } | ForEach-Object { '{{Open}}' + $_.Name }
        """;

    /// <summary>One network after the other, so that one which is not ours to change does not stop the rest.</summary>
    public static string Restore(IReadOnlyDictionary<string, string> outbound) => $$"""
        {{Group}}
        $failed = @()
        {{string.Join('\n', Networks.Select(network => $"try {{ Set-NetFirewallProfile -PolicyStore PersistentStore -Profile {network} -DefaultOutboundAction {ActionFor(outbound, network)} }} catch {{ $failed += $_.Exception.Message }}"))}}
        {{RemoveRules}}
        {{CountRules()}}
        if ($failed) { throw ($failed -join ' ') }
        """;

    public static string CountRules() => $"'{Count}' + @(Get-NetFirewallRule -Group '{TorOnlyMode.RuleGroup}' -ErrorAction SilentlyContinue).Count";

    /// <summary>
    /// PowerShell takes the round quotation marks of a text processor for straight ones. A path can hold them, and this runs
    /// as administrator.
    /// </summary>
    internal static string Quoted(string text) => $"'{string.Concat(text.Select(letter => letter is '\'' or (>= '‘' and <= '‛') ? $"{letter}{letter}" : $"{letter}"))}'";

    private static string List(IReadOnlyList<string> all) => $"@({string.Join(", ", all.Select(Quoted))})";

    /// <summary>From a file, so only what Windows knows is passed on.</summary>
    private static string ActionFor(IReadOnlyDictionary<string, string> outbound, string network) =>
        outbound.FirstOrDefault(entry => entry.Key.Equals(network, StringComparison.OrdinalIgnoreCase)).Value switch
        {
            "Block" => "Block",
            "NotConfigured" => "NotConfigured",
            _ => "Allow",
        };
}
