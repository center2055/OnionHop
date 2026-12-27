using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using OnionHop.App.Languages;

namespace OnionHop.App.Tests.Languages;

/// <summary>The files with the texts. What is wrong in one of them is found here and not by the people who read it.</summary>
public sealed partial class LanguageFilesTests
{
    /// <summary>The drawing has no Persian words for these. Until somebody writes them they are English.</summary>
    private static readonly IReadOnlyList<string> NotInPersianYet =
        ["page.later", "home.later", "tray.open", "window.minimize", "window.maximize", "window.restore", "search.clear"];

    public static TheoryData<string> Codes => [.. Language.All.Select(language => language.Code)];

    [Fact]
    public void All_languages_of_3x_are_there_and_no_other_file() => Assert.Equal(
        ["azb.json", "ckb.json", "de.json", "en.json", "fa.json", "fr.json", "ru.json", "zh.json"],
        typeof(Texts).Assembly.GetManifestResourceNames().Where(name => name.EndsWith(".json", StringComparison.Ordinal)).Order(StringComparer.Ordinal));

    [Theory]
    [MemberData(nameof(Codes))]
    public void No_text_is_there_twice(string code) => Assert.Empty(Keys(File(code)).GroupBy(key => key).Where(same => same.Count() > 1).Select(same => same.Key));

    [Theory]
    [MemberData(nameof(Codes))]
    public void Every_text_exists_in_English_too(string code) => Assert.Empty(Keys(File(code)).Except(Keys(File("en"))));

    [Theory]
    [MemberData(nameof(Codes))]
    public void No_text_is_empty(string code) => Assert.DoesNotContain(Entries(File(code)).Values, string.IsNullOrWhiteSpace);

    [Theory]
    [MemberData(nameof(Codes))]
    public void Every_text_has_the_same_places_for_values_as_in_English(string code)
    {
        var english = Entries(File("en"));
        var wrong = Entries(File(code)).Where(entry => !Places(entry.Value).SequenceEqual(Places(english[entry.Key]))).Select(entry => entry.Key);

        Assert.Empty(wrong);
    }

    [Fact]
    public void German_has_every_text() => Assert.Empty(Keys(File("en")).Except(Keys(File("de"))));

    [Fact]
    public void Persian_has_every_text_that_the_drawing_has() => Assert.Equal(NotInPersianYet.Order(), Keys(File("en")).Except(Keys(File("fa"))).Order());

    [Fact]
    public void Every_text_that_the_app_asks_for_exists()
    {
        var known = Keys(File("en")).ToHashSet();
        var groups = known.Select(key => key.Split('.')[0]).ToHashSet();

        var asked = Asked().Where(key => groups.Contains(key.Split('.')[0])).ToList();

        Assert.True(asked.Count > 20, "A test that looks at nothing is always green.");
        Assert.Empty(asked.Except(known));
    }

    [Fact]
    public void Every_text_is_shown_somewhere() => Assert.Empty(Keys(File("en")).Except(Asked()));

    [Fact]
    public void The_checks_above_find_what_they_look_for()
    {
        const string file = """{ "a": "x {0}", "a": "y", "b": { "one": "{0}", "many": "{0}" } }""";

        Assert.Equal(["a", "a", "b.one", "b.many"], Keys(file));
        Assert.Equal(["{0}", "{1}"], Places("{1} of {0} and {1}"));
    }

    private static IEnumerable<string> Asked() =>
        AppSource.Read(".axaml").SelectMany(file => InLook().Matches(file.Text))
            .Concat(AppSource.Read(".cs").SelectMany(file => InCode().Matches(file.Text)))
            .Select(match => match.Groups[1].Value)
            .Distinct();

    private static List<string> Places(string text) => [.. Place().Matches(text).Select(match => match.Value).Distinct().Order(StringComparer.Ordinal)];

    private static string File(string code)
    {
        using var reader = new StreamReader(typeof(Texts).Assembly.GetManifestResourceStream($"{code}.json")!);
        return reader.ReadToEnd();
    }

    private static Dictionary<string, string> Entries(string json) => Read(json).GroupBy(entry => entry.Key).ToDictionary(same => same.Key, same => same.Last().Text);

    private static IEnumerable<string> Keys(string json) => Read(json).Select(entry => entry.Key);

    /// <summary>Reads the file itself, because every reader that makes objects of it forgets the first one of two.</summary>
    private static List<(string Key, string Text)> Read(string json)
    {
        var entries = new List<(string, string)>();
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json));
        var path = new Stack<string>();
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.PropertyName) path.Push(reader.GetString()!);
            else if (reader.TokenType == JsonTokenType.String) entries.Add((string.Join('.', path.Reverse()), reader.GetString()!));
            if (reader.TokenType == JsonTokenType.String || (reader.TokenType == JsonTokenType.EndObject && path.Count > 0)) path.Pop();
        }

        return entries;
    }

    [GeneratedRegex(@"\{\d\}")]
    private static partial Regex Place();

    [GeneratedRegex(@"\{DynamicResource ([a-z]+\.[a-zA-Z]+)\}")]
    private static partial Regex InLook();

    [GeneratedRegex(@"""([a-z]+\.[a-zA-Z]+)""")]
    private static partial Regex InCode();
}
