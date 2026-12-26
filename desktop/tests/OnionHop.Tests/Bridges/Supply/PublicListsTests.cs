using System.Net;
using OnionHop.Core.Bridges;
using OnionHop.Core.Bridges.Supply;

namespace OnionHop.Tests.Bridges.Supply;

public sealed class PublicListsTests
{
    [Fact]
    public void Each_kind_has_two_places()
    {
        Assert.Equal(
            [
                "https://raw.githubusercontent.com/center2055/OnionHop-Bridges-Collector/main/bridge/vanilla_tested.txt",
                "https://center2055.github.io/OnionHop-Bridges-Collector/bridge/vanilla_tested.txt",
            ],
            PublicLists.AddressesOf(Transport.Plain).Select(address => address.AbsoluteUri));
        Assert.EndsWith("/obfs4_tested.txt", PublicLists.AddressesOf(Transport.Obfs4).First().AbsoluteUri);
        Assert.EndsWith("/webtunnel_tested.txt", PublicLists.AddressesOf(Transport.WebTunnel).First().AbsoluteUri);
    }

    /// <summary>Rubbish, bridges of another kind and a second one in the same network do not make a list longer.</summary>
    [Theory]
    [InlineData(19, true)]
    [InlineData(18, false)]
    [InlineData(0, false)]
    public void A_list_with_fewer_than_twenty_bridges_is_not_worth_using(int count, bool isWorthIt)
    {
        var text = $"{ListText.Of(Transport.Obfs4, count)}\n<html>\nobfs4 192.0.2.1:443 damaged\n{ListText.Of(Transport.Plain, 30)}\n{Sample.Obfs4(8)}\n{Sample.Obfs4(9)}";
        Assert.Equal(isWorthIt ? count + 1 : null, PublicLists.Choose(text, Transport.Obfs4, new Random(1))?.Length);
    }

    [Fact]
    public void At_most_sixty_are_chosen_and_everybody_gets_others_44()
    {
        var text = ListText.Of(Transport.Obfs4, 150);
        var one = PublicLists.Choose(text, Transport.Obfs4, new Random(1))!.Value;
        var other = PublicLists.Choose(text, Transport.Obfs4, new Random(2))!.Value;
        Assert.Equal(60, one.Length);
        Assert.NotEqual(one, other);
        Assert.False(one.ToHashSet().SetEquals(other));
    }

    /// <summary>To block one network or one website must not cost more than one bridge.</summary>
    [Fact]
    public void No_two_are_neighbours()
    {
        var obfs4 = string.Join('\n', Enumerable.Range(0, 200).Select(number => ListText.Line(Transport.Obfs4, number % 40, number)));
        var chosen = PublicLists.Choose(obfs4, Transport.Obfs4, new Random(1))!.Value;
        Assert.Equal(40, chosen.Length);
        Assert.Equal(40, chosen.Select(bridge => string.Join('.', bridge.Host.Split('.')[..2])).Distinct().Count());

        var websites = string.Join('\n', Enumerable.Range(0, 100).Select(number => $"webtunnel [2001:db8::{number:x}]:443 {ListText.Fingerprint(number)} url=https://Site{number % 25}.example/{number}"));
        Assert.Equal(25, PublicLists.Choose(websites, Transport.WebTunnel, new Random(1))!.Value.Length);

        var newer = string.Join('\n', Enumerable.Range(0, 100).Select(number => $"[2001:db8:{number % 30:x}::{number:x}]:9001 {ListText.Fingerprint(number)}"));
        Assert.Null(PublicLists.Choose(newer, Transport.Plain, new Random(1)));
    }

    [Fact]
    public void The_lists_in_the_program_pass_their_own_rules() =>
        Assert.All(PublicLists.Kinds, kind => Assert.NotNull(PublicLists.Choose(string.Join('\n', BundledData.Lists.Select(bridge => bridge.Raw)), kind, new Random(1))));
}

/// <summary>Public lists as they come from the collector, with addresses that belong to nobody.</summary>
internal static class ListText
{
    public static string Of(Transport kind, int count, int from = 0) => string.Join('\n', Enumerable.Range(from, count).Select(number => Line(kind, number, number)));

    /// <param name="kind">One of those with a list.</param>
    /// <param name="network">Which half of the address or which website it has.</param>
    /// <param name="number">Makes it another bridge.</param>
    public static string Line(Transport kind, int network, int number)
    {
        // The range 10.0.0.0/8 has 256 networks of this size, and no test here contacts one.
        var address = new IPAddress([10, (byte)network, (byte)(number / 250), (byte)(number % 250 + 1)]);
        return kind switch
        {
            Transport.Obfs4 => $"obfs4 {address}:443 {Fingerprint(number)} cert={Sample.Cert} iat-mode=0",
            Transport.WebTunnel => $"webtunnel [2001:db8::{number + 1:x}]:443 {Fingerprint(number)} url=https://site{network}.example/{number}",
            _ => $"{address}:9001 {Fingerprint(number)}",
        };
    }

    public static string Fingerprint(int number) => number.ToString("X40", System.Globalization.CultureInfo.InvariantCulture);
}
