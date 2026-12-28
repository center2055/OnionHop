using System.Runtime.Versioning;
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

        """;

    public FirewallScriptsTests() => Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has this PowerShell.");

    /// <summary>A rule that stays off when the mode ends belongs to somebody, and nobody else would tell him (#94).</summary>
    [Theory]
    [InlineData(true, "on")]
    [InlineData(false, "off")]
    public async Task A_rule_that_does_not_follow_is_told_and_the_others_are_switched(bool on, string word)
    {
        var (exitCode, said) = await RunAsync(FirewallScripts.Switch(["first", "held", "gone", "Game's rule"], on));

        Assert.Equal([$"{word} first", $"{word} Game's rule", "ERROR held: Access is denied."], said);
        Assert.Equal(1, exitCode);
    }

    [Fact]
    public async Task A_rule_that_is_gone_by_now_does_not_matter()
    {
        var (exitCode, said) = await RunAsync(FirewallScripts.Switch(["gone", "last"], on: true));

        Assert.Equal(["on last"], said);
        Assert.Equal(0, exitCode);
    }

    private static Task<(int ExitCode, IReadOnlyList<string> Said)> RunAsync(string script) =>
        new SystemTool(TimeProvider.System).RunScriptAsync(OwnCommands + script, TestContext.Current.CancellationToken).InTimeAsync();
}
