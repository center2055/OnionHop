using System.Text.RegularExpressions;

namespace OnionHop.Tests.Guards;

/// <summary>
/// Every request of OnionHop needs a named way. A second web client would follow the proxy of the system, or look up a name
/// where the provider can see it, and nobody would notice.
/// </summary>
public sealed partial class WebClientGuard
{
    private const string Home = "src/OnionHop.Core/Net/RouteClient.cs";

    [Fact]
    public void Only_the_route_client_asks_websites() => Found.Nothing(SourceTree.ReadCSharp().Where(file => file.Path.StartsWith("src/", StringComparison.Ordinal) && file.Path != Home).SelectMany(Find));

    [Fact]
    public void The_route_client_is_where_it_is_expected() => Assert.NotEmpty(SourceTree.ReadCSharp().Where(file => file.Path == Home).SelectMany(Find));

    [Theory]
    [InlineData("using var client = new HttpClient();")]
    [InlineData("HttpClient client = new(handler);")]
    [InlineData("var handler = new SocketsHttpHandler();")]
    [InlineData("var client = new HttpMessageInvoker(handler);")]
    [InlineData("var request = WebRequest.CreateHttp(address);")]
    public void A_second_client_is_found(string line) => Assert.NotEmpty(Find(new SourceFile("src/A.cs", line)));

    [Theory]
    [InlineData("// HttpClient is not used")]
    [InlineData("var question = new WebQuestion(address);")]
    public void Everything_else_is_left_alone(string line) => Assert.Empty(Find(new SourceFile("src/A.cs", line)));

    private static IEnumerable<string> Find(SourceFile file)
    {
        var code = CSharpText.Read(file.Text).Code;
        return Client().Matches(code).Select(match => $"{file.Path}:{CSharpText.LineAt(code, match.Index)} {match.Value}");
    }

    [GeneratedRegex(@"\b(HttpClient|HttpMessageInvoker|\w*Http\w*Handler|WebRequest|WebClient)\b")]
    private static partial Regex Client();
}
