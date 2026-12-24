using System.Text.RegularExpressions;

namespace OnionHop.Tests.Guards;

/// <summary>Nobody can wait for an async void, and an error in it ends the program. Only window events need it.</summary>
public sealed partial class AsyncVoidGuard
{
    [Fact]
    public void Async_void_is_used_only_for_window_events() => Found.Nothing(SourceTree.ReadCSharp().SelectMany(Find));

    [Fact]
    public void A_wrong_method_is_found()
    {
        const string code = """
            class A
            {
                // async void Comment() { }
                async void Load() { }
                private async void OnClick(object? sender, RoutedEventArgs e) => await Load();
                protected override async void OnOpened(EventArgs e) => await Load();
                async Task Good() { }
                void Listen() => session.Progress += async (sender, e) => await Load();
                void Show() => Dispatcher.UIThread.Post(async () => await Load());
            }
            """;

        Assert.Equal(["src/OnionHop.App/A.cs:4 Load", "src/OnionHop.App/A.cs:9 Post"], Find(new SourceFile("src/OnionHop.App/A.cs", code)));
        Assert.Equal(
            [
                "src/OnionHop.Core/A.cs:4 Load", "src/OnionHop.Core/A.cs:5 OnClick", "src/OnionHop.Core/A.cs:6 OnOpened",
                "src/OnionHop.Core/A.cs:8 +=", "src/OnionHop.Core/A.cs:9 Post",
            ],
            Find(new SourceFile("src/OnionHop.Core/A.cs", code)));
    }

    private static IEnumerable<string> Find(SourceFile file)
    {
        var code = CSharpText.Read(file.Text).Code;
        var mayHandleEvents = file.Path.StartsWith("src/OnionHop.App/", StringComparison.Ordinal);
        return AsyncVoid().Matches(code)
            .Where(method => !(mayHandleEvents && EventParameters().IsMatch(method.Groups["parameters"].Value)))
            .Concat(AsyncLambda().Matches(code).Where(lambda => !(mayHandleEvents && lambda.Groups["name"].Value == "+=")))
            .Select(match => $"{file.Path}:{CSharpText.LineAt(code, match.Index)} {match.Groups["name"].Value}");
    }

    [GeneratedRegex(@"\basync\s+void\s+(?<name>\w+)[^(]*\((?<parameters>[^)]*)\)")]
    private static partial Regex AsyncVoid();

    // These lambdas are an async void as well. Dispatcher.UIThread.InvokeAsync can be waited for, Post cannot.
    [GeneratedRegex(@"((?<name>\+=)|\b(?<name>Post)\()\s*(static\s+)?async\b")]
    private static partial Regex AsyncLambda();

    [GeneratedRegex(@"^\s*(object\??\s+\w+\s*,\s*)?[\w.]*EventArgs(<\w+>)?\s+\w+\s*$")]
    private static partial Regex EventParameters();
}
