namespace OnionHop.Tests.Guards;

/// <summary>Texts and comments use the signs of a normal keyboard. A long dash can also be written as a number.</summary>
public sealed class WritingGuard
{
    private static readonly string[] LongDashes =
        ["\u2013", "\u2014", @"\u2013", @"\u2014", "&ndash;", "&mdash;", "&#8211;", "&#8212;", "&#x2013;", "&#x2014;"];

    [Fact]
    public void No_long_dash_is_used() => Found.Nothing(SourceTree.ReadAll().SelectMany(Find));

    [Theory]
    [InlineData("a \u2013 b")]
    [InlineData("a\u2014b")]
    [InlineData("a &mdash; b")]
    [InlineData("a &#8211; b")]
    [InlineData(@"{ ""home_title"": ""a \u2014 b"" }")]
    public void A_long_dash_is_found(string line) =>
        Assert.Equal(["docs/a.md:2"], Find(new SourceFile("docs/a.md", "a - b\n" + line)));

    private static IEnumerable<string> Find(SourceFile file) => file.Text.Split('\n').Index()
        .Where(line => !file.EndsWith("/WritingGuard.cs") && LongDashes.Any(dash => line.Item.Contains(dash, StringComparison.OrdinalIgnoreCase)))
        .Select(line => $"{file.Path}:{line.Index + 1}");
}
