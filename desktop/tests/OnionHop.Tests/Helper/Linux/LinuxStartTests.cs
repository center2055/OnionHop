using OnionHop.Tunnel;

namespace OnionHop.Tests.Helper.Linux;

/// <summary>The one thing that a start does in another order than on Windows.</summary>
public sealed class LinuxStartTests
{
    /// <summary>In the first hundredths of a second after the start names went past the tunnel without the rule (E1).</summary>
    [Fact]
    public async Task Names_are_closed_before_the_tunnel_program_starts_and_at_each_of_its_starts()
    {
        await using var lab = new HelperLab { Computer = new FakeComputer { HasRulesBeforeStart = true } };
        await lab.WelcomeAsync();
        await lab.StartAsync();

        lab.Computer.Core!.End(1);
        await lab.HearUntilAsync(happened => happened is HelperEvent.StateChanged { State.Tunnel: TunnelState.Running });

        var calls = lab.Computer.Calls.All.Where(call => call.StartsWith("add rules", StringComparison.Ordinal) || call.StartsWith("run", StringComparison.Ordinal));
        Assert.Equal(
            ["add rules, journal: Files FirewallRules end", "run, journal: Files FirewallRules TunnelProgram end", "add rules, journal: Files FirewallRules TunnelProgram end", "run, journal: Files FirewallRules TunnelProgram end"],
            calls);
    }
}
