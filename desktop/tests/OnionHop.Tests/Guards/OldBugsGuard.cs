using System.Globalization;
using System.Text.RegularExpressions;

namespace OnionHop.Tests.Guards;

/// <summary>
/// Every bug that 3.x ever had is looked after in V4: a lesson names the step that takes care of it, and an open bug
/// of 3.13 has a step or a reason why it is gone. The steps are listed at the end of docs/lessons.md.
/// This class goes together with the folder OnionHop/.
/// </summary>
public sealed partial class OldBugsGuard
{
    private static readonly string Lessons = File.ReadAllText(Path.Combine(SourceTree.Desktop, "docs", "lessons.md"));
    private static readonly string OldBugs = File.ReadAllText(Path.Combine(SourceTree.Desktop, "docs", "old-bugs.md"));

    [Fact]
    public void Every_issue_of_the_old_program_has_a_lesson()
    {
        var source = Path.Combine(SourceTree.Repository, "OnionHop", "src");
        var old = Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories)
            .Where(path => Path.GetExtension(path) is ".cs" or ".axaml")
            .Append(Path.Combine(SourceTree.Repository, "CHANGELOG.md"))
            .Select(File.ReadAllText)
            .ToList();

        Assert.True(old.Count > 100, $"Only {old.Count} files found in {source}.");
        Found.Nothing(MissingIssues(old, Lessons).Select(issue => $"#{issue} has no lesson"));
    }

    [Fact]
    public void Every_lesson_and_every_bug_has_a_step_or_a_reason()
    {
        var steps = Steps(Lessons);

        Assert.Equal(Enumerable.Range(1, 30), steps);
        Found.Nothing(LinesWithoutStep(Lessons, steps));
        Found.Nothing(LinesWithoutStep(OldBugs, steps));
    }

    [Fact]
    public void An_issue_without_a_lesson_is_found()
    {
        string[] old = ["// The window froze (#12).", "// See #13 and\n#14", "Text=\"&#220;ber\" Color=\"#123456\" Fill=\"#777\""];

        Assert.Equal([14], MissingIssues(old, "- [2] Never freeze. #12, #13.\n- [2] Other. #140."));
    }

    [Fact]
    public void A_line_without_a_step_or_reason_is_found()
    {
        const string text = """
            Text above the list.
            - [2, 3] Fine.
            - [9] No such step.
            - [gone] Fine. Reason: the function is gone.
            - [gone] No reason.
            - No step at all.
            """;

        Assert.Equal(
            ["- [9] No such step.", "- [gone] No reason.", "- No step at all."],
            LinesWithoutStep(text, [2, 3]));
    }

    private static IEnumerable<int> MissingIssues(IEnumerable<string> old, string lessons)
    {
        var known = Issues(lessons).ToHashSet();
        return old.SelectMany(Issues).Distinct().Where(issue => !known.Contains(issue)).Order();
    }

    private static IEnumerable<int> Issues(string text) =>
        IssueNumber().Matches(text).Select(match => int.Parse(match.Groups["number"].Value, CultureInfo.InvariantCulture));

    private static List<int> Steps(string lessons) =>
        [.. Step().Matches(lessons).Select(match => int.Parse(match.Groups["number"].Value, CultureInfo.InvariantCulture))];

    private static IEnumerable<string> LinesWithoutStep(string text, IReadOnlyCollection<int> steps) => text
        .ReplaceLineEndings("\n").Split('\n')
        .Where(line => line.StartsWith("- ", StringComparison.Ordinal))
        .Where(line => !(line.StartsWith("- [gone] ", StringComparison.Ordinal) && line.Contains(" Reason: ", StringComparison.Ordinal)))
        .Where(line => !(StepsOfLine().Match(line) is { Success: true } match
            && match.Groups["number"].Captures.All(c => steps.Contains(int.Parse(c.Value, CultureInfo.InvariantCulture)))));

    // Not in front of it: "&" of a sign in XML, or the quote in front of a colour.
    [GeneratedRegex(@"(?<![&0-9A-Za-z""])#(?<number>[0-9]{1,4})\b")]
    private static partial Regex IssueNumber();

    [GeneratedRegex(@"^\| (?<number>[0-9]+) \|", RegexOptions.Multiline)]
    private static partial Regex Step();

    [GeneratedRegex(@"^- \[(?<number>[0-9]+)(, (?<number>[0-9]+))*\] \S")]
    private static partial Regex StepsOfLine();
}
