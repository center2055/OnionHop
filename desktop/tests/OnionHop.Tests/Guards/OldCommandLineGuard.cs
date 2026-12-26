using System.Text.RegularExpressions;
using OnionHop.Tests.Cli;

namespace OnionHop.Tests.Guards;

/// <summary>
/// No option, value or command of 3.13 is forgotten: the lists that V4 is tested with have all that stand in its source. This
/// class goes together with the folder OnionHop/.
/// </summary>
public sealed partial class OldCommandLineGuard
{
    [Fact]
    public void Every_option_of_the_old_command_line_is_tested()
    {
        var names = Words(Between(Source("ConnectArguments.cs"), "KnownOptions", "};"));
        Assert.True(names.Count >= 26, $"Only {names.Count} options found.");
        Assert.Empty(names.Except(OptionTests.OldOptions.Select(option => option.Split('=')[0])));
    }

    [Fact]
    public void Every_value_that_the_old_command_line_lists_is_tested()
    {
        var values = Row().Matches(Between(Source("ConnectArguments.cs"), "CheckedValues", "};"))
            .SelectMany(row => Words(row.Groups[2].Value), (row, value) => $"{row.Groups[1].Value}={value}").ToList();
        Assert.True(values.Count >= 46, $"Only {values.Count} values found.");
        Assert.Empty(values.Except(OptionTests.OldOptions));
    }

    [Fact]
    public void Every_command_of_the_old_command_line_is_tested()
    {
        var names = Case().Matches(Between(Source("Program.cs"), "ExecuteCommandAsync(IReadOnlyList<string> tokens, bool", "// ----- Connect -")).Select(match => match.Groups[1].Value).ToList();
        Assert.True(names.Count >= 45, $"Only {names.Count} commands found.");
        Assert.Empty(names.Except(OptionTests.OldCommands));
    }

    private static List<string> Words(string text) => [.. Word().Matches(text).Select(match => match.Groups[1].Value)];

    private static string Source(string file) => File.ReadAllText(Path.Combine(SourceTree.Repository, "OnionHop", "src", "OnionHopV3.Cli", file));

    private static string Between(string text, string from, string to)
    {
        var start = text.IndexOf(from, StringComparison.Ordinal);
        return text[start..text.IndexOf(to, start, StringComparison.Ordinal)];
    }

    [GeneratedRegex("\"([^\"]+)\"")]
    private static partial Regex Word();

    /// <summary>["mode"] = ("proxy or tun", ["proxy", "tun"]),</summary>
    [GeneratedRegex("""\["([a-z-]+)"\]\s*=\s*\("[^"]*",\s*\[([^\]]*)\]""")]
    private static partial Regex Row();

    [GeneratedRegex("case \"([^\"]+)\":")]
    private static partial Regex Case();
}
