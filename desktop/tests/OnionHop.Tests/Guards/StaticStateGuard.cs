using System.Text.RegularExpressions;

namespace OnionHop.Tests.Guards;

/// <summary>
/// A static field that changes couples everything with everything, and tests that run side by side disturb each other.
/// "readonly" protects only the field and not a list in it: declare it as IReadOnlyList, IReadOnlySet and so on.
/// </summary>
public sealed partial class StaticStateGuard
{
    [Fact]
    public void No_static_field_changes() => Found.Nothing(SourceTree.ReadCSharp().SelectMany(Find));

    [Theory]
    [InlineData("private static int _count;")]
    [InlineData("private static int _a, _b;")]
    [InlineData("static Session? Current = null;")]
    [InlineData("internal static volatile bool Running;")]
    [InlineData("private static (int A, int B) _pair;")]
    [InlineData("public static string Name { get; set; } = x;")]
    [InlineData("public static string Name { get; private set; }")]
    [InlineData("public static event EventHandler? Changed;")]
    [InlineData("private static readonly Dictionary<string, int> Cache = new();")]
    [InlineData("private static readonly ConcurrentDictionary<string, int> Cache = [];")]
    [InlineData("private static readonly System.Collections.Generic.List<int> Cache = [];")]
    [InlineData("private static readonly Random Chance = new();")]
    [InlineData("private static Dictionary<string, (int A, int B)> _cache = new();")]
    [InlineData("private static Func<int, List<(int, int)>>? _make;")]
    [InlineData("static public int Count;")]
    [InlineData("public static int Count { get; set { field = value; } }")]
    public void A_field_that_changes_is_found(string member) => Assert.Single(Find(In(member)));

    [Theory]
    [InlineData("private static readonly int Most = 3;")]
    [InlineData("private static readonly IReadOnlyDictionary<string, int> Table = new Dictionary<string, int>();")]
    [InlineData("public static string Name { get; } = x;")]
    [InlineData("public static string Name => \"static int x;\";")]
    [InlineData("public static int Add(int a) { var b = a; return b; }")]
    [InlineData("public static bool operator ==(A a, A b) => true;")]
    [InlineData("public static IEnumerable<int> Map(Func<int, int> change, int most) => [];")]
    [InlineData("static abstract IEnumerable<int> All(Func<int, int> change, int most);")]
    [InlineData("static readonly public int Most = 3;")]
    [InlineData("static A() { }")]
    [InlineData("private static partial Regex Word();")]
    [InlineData("var x = list.Select(static a => a);")]
    [InlineData("var x = list.Aggregate(static (a, b) => a);")]
    [InlineData("static class B { }")]
    [InlineData("public static class B;")]
    [InlineData("// static int x;")]
    public void Everything_else_is_left_alone(string member) => Assert.Empty(Find(In(member)));

    [Fact]
    public void A_using_is_no_field() => Assert.Empty(Find(new SourceFile("src/A.cs", "using static System.Math;\nglobal using static System.Math;")));

    private static SourceFile In(string member) => new("src/A.cs", $"class A\n{{\n    {member}\n}}");

    private static IEnumerable<string> Find(SourceFile file)
    {
        var code = CSharpText.Read(file.Text).Code;
        return StaticField().Matches(code).Concat(StaticSetter().Matches(code)).Concat(StaticCollection().Matches(code))
            .Select(match => $"{file.Path}:{CSharpText.LineAt(code, match.Index)} {match.Value}");
    }

    // One type and one name, followed by "=" or ";". A type can be a tuple or have one inside.
    [GeneratedRegex(@"(?<!\busing\s+)\bstatic\s+((volatile|event|new|unsafe|public|private|protected|internal)\s+)*(?!(readonly|partial|class)\b)(\([^()]*\)\??|[\w.]+(<[^;={}()]*(\([^()]*\)[^;={}()]*)*>)?[\w\[\]?,]*)\s+\w+\s*(;|,|=(?![>=]))")]
    private static partial Regex StaticField();

    [GeneratedRegex(@"\bstatic\s+[^;={}()]+\{[^{}]*\bset\b")]
    private static partial Regex StaticSetter();

    [GeneratedRegex(@"\bstatic\s+readonly\s+([\w.]+\.)?(Concurrent\w+|List|Dictionary|HashSet|Queue|Stack|SortedDictionary|SortedSet|StringBuilder|Random)\b")]
    private static partial Regex StaticCollection();
}
