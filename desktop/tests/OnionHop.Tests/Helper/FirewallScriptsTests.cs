using System.Runtime.Versioning;
using OnionHop.Core;
using OnionHop.Helper.Windows;

namespace OnionHop.Tests.Helper;

/// <summary>The scripts for the firewall in the real PowerShell, with commands of our own in the place of the real ones.</summary>
[SupportedOSPlatform("windows")]
public sealed class FirewallScriptsTests
{
    /// <summary>Without the modules of Windows its real commands cannot even be found, so nothing on this computer changes.</summary>
    private const string OwnCommands = """
        $env:PSModulePath = ''
        function Set-Rule([string]$to, [string]$name) {
          if ($name -eq 'gone') { Write-Error 'No such rule.' -Category ObjectNotFound }
          elseif ($name -eq 'held') { Write-Error 'Access is denied.' -Category PermissionDenied }
          else { "$to $name" }
        }
        function Enable-NetFirewallRule { [CmdletBinding()] param($PolicyStore, $Name) Set-Rule 'on' $Name }
        function Disable-NetFirewallRule { [CmdletBinding()] param($PolicyStore, $Name) Set-Rule 'off' $Name }
        function Set-NetFirewallProfile {
          [CmdletBinding()] param($PolicyStore, [string[]]$Profile, $DefaultOutboundAction)
          if ("$Profile" -eq 'Private') { Write-Error 'The company says no.' }
          "${Profile}: $DefaultOutboundAction"
        }
        function Get-NetFirewallProfile { [CmdletBinding()] param($PolicyStore) [pscustomobject]@{ Name = 'Public'; DefaultOutboundAction = 'Block' }, [pscustomobject]@{ Name = 'Private'; DefaultOutboundAction = 'Allow' } }
        function Get-NetFirewallRule { [CmdletBinding()] param($Group) if (-not $script:Removed) { 'a rule', 'another one' } }
        function Remove-NetFirewallRule { [CmdletBinding()] param([Parameter(ValueFromPipeline)]$Rule) end { $script:Removed = $true; "$Rule is removed" } }

        """;

    public FirewallScriptsTests() => Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has this PowerShell.");

    /// <summary>A rule that stays off when the mode ends belongs to somebody, and nobody else would tell him (#94).</summary>
    [Theory]
    [InlineData(true, "on")]
    [InlineData(false, "off")]
    public async Task A_rule_that_does_not_follow_is_told_and_the_others_are_switched(bool on, string word)
    {
        var (exitCode, said) = await RunAsync(FirewallScripts.Switch(["first", "held", "gone", "Game's rule"], on));

        Assert.Equal([$"{word} first", "STUCK held: Access is denied.", $"{word} Game's rule"], said);
        Assert.Equal(0, exitCode);
    }

    [Fact]
    public async Task A_rule_that_is_gone_by_now_does_not_matter()
    {
        var (exitCode, said) = await RunAsync(FirewallScripts.Switch(["gone", "last"], on: true));

        Assert.Equal(["on last"], said);
        Assert.Equal(0, exitCode);
    }

    /// <summary>The commands stand in for a computer that has both of them and those of other programs with nearly the same name.</summary>
    [Fact]
    public async Task Of_a_crashed_3_x_only_its_own_rules_and_tasks_are_removed()
    {
        const string commands = """
            function Get-NetFirewallRule { [CmdletBinding()] param($DisplayName) "rule $DisplayName" }
            function Get-DnsClientNrptRule { [pscustomobject]@{ Namespace = '.'; Comment = 'OnionHopV3-OnionDnsProxy' }, [pscustomobject]@{ Namespace = '.company'; Comment = 'of the company' } }
            function Remove-DnsClientNrptRule { [CmdletBinding()] param([Parameter(ValueFromPipeline)]$Rule, [switch]$Force) process { "names $($Rule.Namespace) are removed, $Force" } }
            function Get-ScheduledTask { [CmdletBinding()] param([string[]]$TaskName) $TaskName }
            function Unregister-ScheduledTask { [CmdletBinding()] param([Parameter(ValueFromPipeline)]$Task, [switch]$Confirm) process { "task $Task is removed, $Confirm" } }
            function Clear-DnsClientCache { 'forgets names' }

            """;

        var (exitCode, said) = await RunAsync(commands + FirewallScripts.RemoveRulesOf3x);

        Assert.Equal(
            [
                $"rule {Contracts.OldVersion.KillSwitchRule} is removed",
                "names . are removed, True",
                $"task {Contracts.OldVersion.KillSwitchTask} is removed, False",
                $"task {Contracts.OldVersion.DnsTask} is removed, False",
                "forgets names",
            ],
            said);
        Assert.Equal(0, exitCode);
    }

    /// <summary>Also behind one that nobody here may change. What an older version could not know is open, as Windows has it.</summary>
    [Fact]
    public async Task Each_kind_of_network_gets_back_what_it_had()
    {
        var before = new Dictionary<string, string> { ["domain"] = "NotConfigured", ["Private"] = "Allow", ["Public"] = "Block" };

        var (exitCode, said) = await RunAsync(FirewallScripts.Restore(before));

        Assert.Equal(["Domain: NotConfigured", "Public: Block", "another one is removed", "COUNT 0", "ERROR The company says no."], said);
        Assert.Equal(1, exitCode);
        Assert.Equal(["Domain: Allow", "Public: Allow"], (await RunAsync(FirewallScripts.Restore(new Dictionary<string, string> { ["Public"] = "Off" }))).Said.Take(2));
    }

    /// <summary>A computer changes its network at any time, and the policy of a company counts more than all of this.</summary>
    [Fact]
    public async Task Every_kind_of_network_is_closed_and_one_that_is_open_all_the_same_is_told()
    {
        var (_, said) = await RunAsync(FirewallScripts.Close());

        Assert.Equal(["Domain Private Public: Block", "OPEN Private"], said);
    }

    /// <summary>
    /// Only with the limit of the program itself, because the first start of PowerShell on a new machine has taken longer
    /// than the common limit of the tests.
    /// </summary>
    private static Task<(int ExitCode, IReadOnlyList<string> Said)> RunAsync(string script) =>
        new SystemTool(TimeProvider.System).RunScriptAsync(OwnCommands + script, TestContext.Current.CancellationToken);
}
