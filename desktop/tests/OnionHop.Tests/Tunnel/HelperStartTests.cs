using OnionHop.Tunnel;

namespace OnionHop.Tests.Tunnel;

public sealed class HelperStartTests
{
    [Fact]
    public void A_start_line_is_read_as_it_was_written()
    {
        var start = new HelperStart("OnionHop-1a2b", "c3D4", 4711);

        Assert.Equal(start, HelperStart.Parse(start.Arguments));
        Assert.DoesNotContain("c3D4", start.ToString());
    }

    [Theory]
    [InlineData]
    [InlineData("OnionHop-1a2b", "c3D4")]
    [InlineData("OnionHop-1a2b", "c3D4", "4711", "more")]
    [InlineData("", "c3D4", "4711")]
    [InlineData("OnionHop-1a2b", "", "4711")]
    [InlineData(@"..\OnionHop", "c3D4", "4711")]
    [InlineData("OnionHop-1a2b", "c3 D4", "4711")]
    [InlineData("OnionHop-1a2b", "c3D4", "0")]
    [InlineData("OnionHop-1a2b", "c3D4", "-1")]
    [InlineData("OnionHop-1a2b", "c3D4", "app")]
    public void Anything_else_is_no_start_line(params string[] arguments) => Assert.Null(HelperStart.Parse(arguments));
}
