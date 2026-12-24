using System;
using OnionHopV3.App.ViewModels;
using Xunit;

namespace OnionHopV3.Tests.App;

/// <summary>
/// Applying a saved bridge adds one line to the user's own list. The lines already there have to come
/// out as they went in: snowflake and webtunnel lines hold commas themselves.
/// </summary>
public sealed class SavedBridgeApplyTests
{
    private const string Snowflake =
        "snowflake 192.0.2.3:80 2B280B23E1107BB62ABFC40DDCC8824814F80A72 fingerprint=2B280B23E1107BB62ABFC40DDCC8824814F80A72 " +
        "url=https://broker.test/ fronts=front-a.test,front-b.test ice=stun:stun-a.test:3478,stun:stun-b.test:3478 utls-imitate=hellorandomizedalpn";
    private const string Webtunnel =
        "webtunnel [2001:db8::1]:443 DA1ECF055635C1A6ED7F5B5F36296A5E3015CE57 url=https://bridge.test/a,b ver=0.0.3";
    private const string Obfs4 =
        "obfs4 192.0.2.10:443 A143C79FF77B4354E98907944F8B1966C30DBC58 cert=abc iat-mode=0";

    [Fact]
    public void Bridges_already_in_the_list_keep_their_commas()
    {
        var applied = SavedBridgesViewModel.AppendUnique($"{Snowflake}\r\n{Webtunnel}\n", Obfs4, Environment.NewLine, '\n');

        Assert.Equal(string.Join(Environment.NewLine, Snowflake, Webtunnel, Obfs4), applied);
    }

    [Theory]
    [InlineData(Snowflake)]
    [InlineData(Webtunnel)]
    public void A_bridge_with_commas_is_not_added_twice(string line)
    {
        var once = SavedBridgesViewModel.AppendUnique(Obfs4, line, Environment.NewLine, '\n');

        Assert.Equal(once, SavedBridgesViewModel.AppendUnique(once, line, Environment.NewLine, '\n'));
    }

    [Fact]
    public void Sni_hosts_are_still_told_apart_by_commas_and_lines()
    {
        Assert.Equal("a.test, b.test, c.test", SavedBridgesViewModel.AppendUnique("a.test,b.test", "c.test", ", ", '\n', ','));
        Assert.Equal("a.test\nb.test", SavedBridgesViewModel.AppendUnique("a.test\nb.test", "B.test", ", ", '\n', ','));
    }
}
