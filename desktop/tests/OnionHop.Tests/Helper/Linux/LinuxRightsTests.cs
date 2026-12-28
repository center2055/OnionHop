using OnionHop.Helper.Linux;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Helper.Linux;

/// <summary>Docker takes rights away even from root, and without one of them no tunnel can carry Tor.</summary>
public sealed class LinuxRightsTests
{
    [Theory]
    [InlineData("000001ffffffffff", true)]
    [InlineData("00000000a80c35fb", true)]
    [InlineData("00000000a80435fb", false)]
    [InlineData("0000000000000000", false)]
    public void A_container_that_hides_the_programs_of_others_is_told_what_it_needs(string rights, bool isEnough)
    {
        var missing = LinuxRights.WhyNoTunnel($"Name:\tOnionHopHelper\nCapPrm:\t000001ffffffffff\nCapEff:\t{rights}\nCapBnd:\t000001ffffffffff\n");

        if (isEnough) Assert.Null(missing);
        else Assert.Contains("--cap-add SYS_PTRACE", missing);
    }

    /// <summary>The block would stay after a connect that could never have worked.</summary>
    [Fact]
    public async Task What_makes_a_tunnel_useless_is_said_before_the_block_goes_up()
    {
        await using var lab = new HelperLab { Computer = new FakeComputer { WhyNoTunnel = "It cannot work here." } };
        await lab.WelcomeAsync();

        var said = await lab.AskAsync(new HelperCommand.StartTunnel(HelperLab.Plan(), Block: true));

        Assert.Equal(new HelperEvent.Failed(HelperProblem.TunnelDidNotStart, "It cannot work here."), said[^1]);
        Assert.Empty(lab.Computer.Block.Requests);
    }
}
