using System.Reflection;
using OnionHopV3.Cli;
using Xunit;

namespace OnionHopV3.Tests.Cli;

/// <summary>What the commands themselves do about a mistake, where <see cref="ConnectArgumentsTests"/> only covers finding it.</summary>
public sealed class WrongUsageTests
{
    [Theory]
    [InlineData("plan", "--mode", "vpn")]
    [InlineData("plan", "--mdoe", "tun")]
    [InlineData("plan", "--bridge-source", "custm")]
    [InlineData("proxy", "onn")]
    [InlineData("proxy")]
    public async Task A_mistake_ends_with_exit_code_2(params string[] args)
    {
        await using var host = new CliHost();
        // Canceled from the start: without the check "plan" throws instead of looking at the network.
        Assert.Equal(2, await host.ExecuteArgsAsync(args, new CancellationToken(canceled: true)));
    }

    [Theory]
    [InlineData("--bridge-source=", false)]
    [InlineData("--bridge-source=offline", true)]
    public async Task Only_a_source_with_a_value_replaces_the_saved_one(string option, bool expected)
    {
        await using var host = new CliHost();
        var request = typeof(CliHost).GetMethod("ParseConnectRequest", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(host, [new[] { option }, false])!;

        Assert.Equal(expected, request.GetType().GetProperty("BridgeSourceProvided")!.GetValue(request));
    }
}
