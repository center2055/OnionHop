using System.Text.RegularExpressions;

namespace OnionHop.Tests.Guards;

/// <summary>
/// Every request of OnionHop needs a named way. A second web client would follow the proxy of the system, or look up a name
/// where the provider can see it, and nobody would notice.
/// </summary>
public sealed partial class WebClientGuard
{
    /// <summary>The second one belongs to the helper, which has no part of the Core. It only talks to the tunnel program on this computer.</summary>
    private const string Home = "src/OnionHop.Core/Net/RouteClient.cs", ToTheTunnelProgram = "src/OnionHop.Helper/Windows/WindowsComputer.cs";

    [Fact]
    public void Only_the_route_client_asks_websites() =>
        Found.Nothing(SourceTree.ReadCSharp().Where(file => file.Path.StartsWith("src/", StringComparison.Ordinal) && file.Path is not (Home or ToTheTunnelProgram)).SelectMany(Find));

    [Theory]
    [InlineData(Home, 1)]
    [InlineData(ToTheTunnelProgram, 1)]
    public void The_two_places_are_where_they_are_expected_and_have_one_client_each(string path, int clients) =>
        Assert.Equal(clients, NewClient().Count(CSharpText.Read(SourceTree.ReadCSharp().Single(file => file.Path == path).Text).Code));

    /// <summary>That way shares its relays with the browser. Whoever sees a request for our lists there knows who the visitor is.</summary>
    [Fact]
    public void Only_the_check_of_the_traffic_asks_like_a_browser() => Assert.Equal(
        ["src/OnionHop.Core/Connecting/TrafficCheck.cs"],
        SourceTree.ReadCSharp().Where(file => file.Path.StartsWith("src/", StringComparison.Ordinal) && AsBrowser().IsMatch(CSharpText.Read(file.Text).Code)).Select(file => file.Path));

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

    [GeneratedRegex(@"\bnew WebWay\.AsBrowser\b")]
    private static partial Regex AsBrowser();

    [GeneratedRegex(@"\bnew Http(Client|MessageInvoker)\b")]
    private static partial Regex NewClient();
}
