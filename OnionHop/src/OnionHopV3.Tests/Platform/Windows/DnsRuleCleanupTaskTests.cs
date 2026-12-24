using System.Text.RegularExpressions;
using OnionHopV3.Core.Platform.Windows;
using OnionHopV3.Tests.Lab;
using Xunit;

namespace OnionHopV3.Tests.Platform.Windows;

/// <summary>
/// A power cut or a shutdown while connected left the DNS rule for all lookups behind, and no program could
/// find a name any more until OnionHop was started. These only read the scripts, or run them with stand-ins
/// for the commands: the real ones would change the DNS rules and scheduled tasks of whoever runs the tests.
/// </summary>
public sealed class DnsRuleCleanupTaskTests
{
    private const string OnlyOurRules = "Get-DnsClientNrptRule | Where-Object { $_.Comment -eq 'OnionHopV3-OnionDnsProxy' }";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Only_our_rules_are_removed_and_the_task_only_after_them(bool whenUnused)
    {
        var script = whenUnused ? WindowsOnionDnsProxyService.CleanupScript() : WindowsOnionDnsProxyService.RemoveRuleScript;
        Assert.Contains($"{OnlyOurRules} | Remove-DnsClientNrptRule", script);
        Assert.Single(Regex.Matches(script, "Remove-DnsClientNrptRule"));
        // No look at the rules without the filter.
        Assert.Equal(Regex.Matches(script, "Get-DnsClientNrptRule").Count, Regex.Matches(script, Regex.Escape(OnlyOurRules)).Count);
        Assert.EndsWith($"$left = {OnlyOurRules}; if (-not $? -or $left) {{ exit 1 }}; Unregister-ScheduledTask -TaskName 'OnionHop DNS Cleanup' -Confirm:$false; exit 0", script);
    }

    [Fact]
    public void The_task_looks_first_whether_the_rule_is_in_use()
    {
        var script = WindowsOnionDnsProxyService.CleanupScript();
        var check = script.IndexOf("$own.NameServers -contains $_.LocalAddress }) { exit 0 }", System.StringComparison.Ordinal);
        Assert.InRange(check, 0, script.IndexOf("Remove-DnsClientNrptRule", System.StringComparison.Ordinal));
    }

    // Two Windows users can be connected at once. The one who disconnected first took the rule of the other
    // away, and all of that user's lookups went to the provider without a word.
    [Theory]
    [InlineData("127.0.0.1", "127.0.0.1", "127.0.0.1", true)]
    [InlineData("127.0.0.1", "127.0.0.2", "127.0.0.2", false)]
    [InlineData("127.0.0.1", "127.0.0.2", "127.0.0.1", true)]
    [InlineData(null, "127.0.0.1", "127.0.0.1", false)]
    [InlineData(null, "127.0.0.1", "192.0.2.1", true)]
    public void A_session_that_ends_removes_its_own_rule_or_a_dead_one(string? ownAddress, string addressOfRule, string torAnswersAt, bool removed)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var standIns =
            "$rules = [pscustomobject]@{ Comment = 'OnionHopV3-OnionDnsProxy'; NameServers = @('" + addressOfRule + "') }, " +
            "[pscustomobject]@{ Comment = 'Company VPN'; NameServers = @('" + addressOfRule + "') }; " +
            "function Get-DnsClientNrptRule { $global:rules }; " +
            "function Remove-DnsClientNrptRule([switch]$Force) { foreach ($rule in $input) { [Console]::Write('removed ' + $rule.Comment + '; '); $global:rules = @($global:rules -ne $rule) } }; " +
            "function Get-NetUDPEndpoint($LocalPort) { [pscustomobject]@{ LocalAddress = '" + torAnswersAt + "' } }; " +
            "function Unregister-ScheduledTask($TaskName, [switch]$Confirm) { [Console]::Write('no task') }; ";

        var (exitCode, output, errors) = LabComputer.Run("powershell", "-NoProfile", "-Command", standIns + WindowsOnionDnsProxyService.CleanupScript(ownAddress));

        Assert.Equal(removed ? "removed OnionHopV3-OnionDnsProxy; no task" : "", output);
        Assert.Equal((0, ""), (exitCode, errors));
    }

    [Fact]
    public void The_task_gets_the_whole_cleanup_and_runs_as_SYSTEM_at_start_and_logon_also_on_battery()
    {
        // It stands between double quotes, and Windows fills in %names% and $(names) itself.
        Assert.DoesNotMatch(@"[""%]|\$\(", WindowsOnionDnsProxyService.CleanupScript());

        var register = WindowsOnionDnsProxyService.RegisterCleanupTaskScript;
        var argument = Regex.Match(register, @"-Argument '(?<text>(?:[^']|'')*)'").Groups["text"].Value.Replace("''", "'");
        Assert.Equal($"-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"{WindowsOnionDnsProxyService.CleanupScript()}\"", argument);

        Assert.Contains("-TaskName 'OnionHop DNS Cleanup'", register);
        Assert.Contains("-UserId 'S-1-5-18'", register);
        Assert.Contains("-AtStartup", register);
        Assert.Contains("-AtLogOn", register);
        Assert.Contains("-AllowStartIfOnBatteries", register);
    }
}
