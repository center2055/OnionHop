using System.Text.RegularExpressions;
using OnionHopV3.Core.Platform.Windows;
using Xunit;

namespace OnionHopV3.Tests.Platform.Windows;

/// <summary>
/// A power cut or a shutdown while connected left the DNS rule for all lookups behind, and no program could
/// find a name any more until OnionHop was started. These only read the scripts: running them would change
/// the DNS rules and the scheduled tasks of whoever runs the tests.
/// </summary>
public sealed class DnsRuleCleanupTaskTests
{
    private const string OnlyOurRules = "Get-DnsClientNrptRule | Where-Object { $_.Comment -eq 'OnionHopV3-OnionDnsProxy' }";

    [Theory]
    [InlineData(WindowsOnionDnsProxyService.RemoveRuleScript)]
    [InlineData(WindowsOnionDnsProxyService.CleanupScript)]
    public void Only_our_rules_are_removed_and_the_task_only_after_them(string script)
    {
        Assert.Contains($"{OnlyOurRules} | Remove-DnsClientNrptRule", script);
        Assert.Single(Regex.Matches(script, "Remove-DnsClientNrptRule"));
        // No look at the rules without the filter.
        Assert.Equal(Regex.Matches(script, "Get-DnsClientNrptRule").Count, Regex.Matches(script, Regex.Escape(OnlyOurRules)).Count);
        Assert.EndsWith($"$left = {OnlyOurRules}; if (-not $? -or $left) {{ exit 1 }}; Unregister-ScheduledTask -TaskName 'OnionHop DNS Cleanup' -Confirm:$false; exit 0", script);
    }

    [Fact]
    public void The_task_looks_first_whether_the_rule_is_in_use()
    {
        var script = WindowsOnionDnsProxyService.CleanupScript;
        var check = script.IndexOf("{ $own.NameServers -contains $_.LocalAddress }) { exit 0 }", System.StringComparison.Ordinal);
        Assert.InRange(check, 0, script.IndexOf("Remove-DnsClientNrptRule", System.StringComparison.Ordinal));
    }

    [Fact]
    public void The_task_gets_the_whole_cleanup_and_runs_as_SYSTEM_at_start_and_logon_also_on_battery()
    {
        // It stands between double quotes, and Windows fills in %names% and $(names) itself.
        Assert.DoesNotMatch(@"[""%]|\$\(", WindowsOnionDnsProxyService.CleanupScript);

        var register = WindowsOnionDnsProxyService.RegisterCleanupTaskScript;
        var argument = Regex.Match(register, @"-Argument '(?<text>(?:[^']|'')*)'").Groups["text"].Value.Replace("''", "'");
        Assert.Equal($"-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"{WindowsOnionDnsProxyService.CleanupScript}\"", argument);

        Assert.Contains("-TaskName 'OnionHop DNS Cleanup'", register);
        Assert.Contains("-UserId 'S-1-5-18'", register);
        Assert.Contains("-AtStartup", register);
        Assert.Contains("-AtLogOn", register);
        Assert.Contains("-AllowStartIfOnBatteries", register);
    }
}
