namespace OnionHop.Tests.Guards;

/// <summary>The guards are only as good as this reader.</summary>
public sealed class CSharpTextTests
{
    [Theory]
    [InlineData("a = \"one\"; // two", "a = ;", "\"one\"")]
    [InlineData("a /* b \" c */ + d", "a + d", "")]
    [InlineData("x = \"a\\\"b\" + c;", "x = + c;", "\"a\\\"b\"")]
    [InlineData("x = @\"a\\\" + c;", "x = + c;", "@\"a\\\"")]
    [InlineData("x = @\"a\"\"b\\\" + c;", "x = + c;", "@\"a\"\"b\\\"")]
    [InlineData("x = '\"' + c;", "x = + c;", "")]
    [InlineData("x = $\"a{b + \"c\"}d{{e}}\" + f;", "x = b + + f;", "$\"a \"c\" d{{e}}\"")]
    [InlineData("x = $\"{y switch { 1 => 2 }}\";", "x = y switch { 1 => 2 } ;", "$\" \"")]
    [InlineData("x = $$\"\"\"{a{{b}}\"\"\" + c;", "x = b + c;", "$$\"\"\"{a \"\"\"")]
    [InlineData("x = \"\"\"a \"b\" c\"\"\" + d;", "x = + d;", "\"\"\"a \"b\" c\"\"\"")]
    [InlineData("x = @\"\"\"a\"\" b\" + c;", "x = + c;", "@\"\"\"a\"\" b\"")]
    [InlineData("x = $@\"\"\"{a}\"\"\" + c;", "x = a + c;", "$@\"\"\" \"\"\"")]
    public void Code_and_texts_are_told_apart(string source, string code, string strings)
    {
        var read = CSharpText.Read(source);

        Assert.Equal(code, OneBlank(read.Code));
        Assert.Equal(strings, OneBlank(read.Strings));
        Assert.All(read.Code.Zip(source), pair => Assert.True(pair.First == ' ' || pair.First == pair.Second));
        Assert.All(read.Strings.Zip(source), pair => Assert.True(pair.First == ' ' || pair.First == pair.Second));
    }

    [Fact]
    public void A_lone_quote_ends_with_its_line()
    {
        var read = CSharpText.Read("#region 5\" screens\nvar a = \"b\";");

        Assert.Equal("#region 5\nvar a = ;", OneBlank(read.Code).Replace(" \n", "\n", StringComparison.Ordinal));
        Assert.EndsWith("\"b\"", read.Strings.TrimEnd(), StringComparison.Ordinal);
    }

    [Fact]
    public void Lines_stay_where_they_are()
    {
        var read = CSharpText.Read("a\r\n/* b\r\n */ c\n\"\"\"\n d\n \"\"\" e");

        Assert.Equal(3, CSharpText.LineAt(read.Code, read.Code.IndexOf('c', StringComparison.Ordinal)));
        Assert.Equal(5, CSharpText.LineAt(read.Strings, read.Strings.IndexOf('d', StringComparison.Ordinal)));
        Assert.Equal(6, CSharpText.LineAt(read.Code, read.Code.IndexOf('e', StringComparison.Ordinal)));
    }

    private static string OneBlank(string text) => string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries));
}
