using OnionHop.Core.Covering;
using OnionHop.Tests.Tunnel;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Covering;

/// <summary>What a name with such an ending does is in the rules, see RuleOrderTests and routes.txt.</summary>
public sealed class HomeEndingsTests
{
    /// <summary>Some write it with a dot at the end, as DNS servers do.</summary>
    [Theory]
    [InlineData("fritz.box", "fritz.box")]
    [InlineData("fritz.box.", "fritz.box")]
    [InlineData("speedport.ip", "speedport.ip")]
    [InlineData("home", "home")]
    public void The_ending_of_a_common_router_counts(string says, string expected) => Assert.Equal([expected], HomeEndings.For([says], []));

    /// <summary>It could be a cafe that wants to know who looks for www.site.example.</summary>
    [Theory]
    [InlineData("site.example")]
    [InlineData("example")]
    [InlineData("com")]
    [InlineData("abc.onion")]
    [InlineData("box")]
    [InlineData("not.fritz.box")]
    public void Any_other_ending_counts_only_if_the_user_typed_it(string ending)
    {
        Assert.Empty(HomeEndings.For([ending], []));
        Assert.Equal([ending], HomeEndings.For([ending], [ending]));
    }

    [Fact]
    public void Endings_are_written_in_one_way_and_stand_there_once() =>
        Assert.Equal(["corp.example", "fritz.box", "home"], HomeEndings.For(["Fritz.Box.", " fritz.box", "HOME", "corp.example"], ["Corp.Example"]));

    /// <summary>The router writes what it likes, and a plan with one wrong name is refused as a whole.</summary>
    [Fact]
    public void Nothing_that_a_router_says_stops_a_connect()
    {
        string[] nonsense = ["", ".", "..", " ", "two words", "a..b", "192.168.1.1", "::1", "b\u00fcro.example", "\0", new string('a', 254), .. Enumerable.Range(0, 300).Select(number => $"net{number}.example")];

        Assert.Equal(["fritz.box"], HomeEndings.For([.. nonsense, "fritz.box"], []));

        // The same from the user, who could have written it into the file.
        var endings = HomeEndings.For([], nonsense);
        Assert.Equal(PlanCheck.MaxEntries, endings.Length);
        Assert.Null(PlanCheck.Check(Plans.Full with { Names = Plans.Full.Names with { HomeSuffixes = endings } }));
    }
}
