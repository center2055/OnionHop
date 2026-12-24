using System.Text.RegularExpressions;

namespace OnionHop.Tests.Guards;

/// <summary>3.x ended with one class of 5,500 lines that nobody dared to change. A partial class counts as one.</summary>
public sealed partial class ClassLengthGuard
{
    private const int MostLines = 600;

    [Fact]
    public void No_class_is_longer_than_600_lines() => Found.Nothing(Find(SourceTree.ReadCSharp(), MostLines));

    [Fact]
    public void A_long_class_is_found()
    {
        var files = new[]
        {
            new SourceFile("src/X/A.cs", "namespace N;\nclass Short { }\nrecord Line(int A);\nclass Long<T> where T : class\n{\n  void A() { }\n\n}"),
            new SourceFile("src/X/B.cs", "partial class Parts\n{\n}\n// class Comment {\n"),
            new SourceFile("src/X/C.cs", "partial class Parts\n{\n}\n"),
        };

        Assert.Equal(["src/X/A.cs: Long has 5 lines", "src/X/B.cs: Parts has 6 lines"], Find(files, mostLines: 4));
    }

    private static IEnumerable<string> Find(IEnumerable<SourceFile> files, int mostLines) => files
        .SelectMany(TypesIn)
        .GroupBy(type => type.Key)
        .Select(parts => (parts.First().Path, parts.First().Name, Lines: parts.Sum(part => part.Lines)))
        .Where(type => type.Lines > mostLines)
        .Select(type => $"{type.Path}: {type.Name} has {type.Lines} lines");

    private static IEnumerable<(string Key, string Path, string Name, int Lines)> TypesIn(SourceFile file)
    {
        var code = CSharpText.Read(file.Text).Code;
        foreach (Match match in TypeStart().Matches(code))
        {
            var name = match.Groups["name"].Value;
            var project = string.Join('/', file.Path.Split('/').Take(2));
            var key = match.Groups["partial"].Success ? $"{project}:{name}" : $"{file.Path}:{match.Index}";
            yield return (key, file.Path, name, code[match.Index..EndOfType(code, match.Index)].Count(c => c == '\n') + 1);
        }
    }

    private static int EndOfType(string code, int start)
    {
        var depth = 0;
        for (var i = start; i < code.Length; i++)
        {
            depth += code[i] switch { '{' => 1, '}' => -1, _ => 0 };
            if (depth == 0 && code[i] is ';' or '}')
            {
                return i;
            }
        }

        return code.Length;
    }

    [GeneratedRegex(@"\b(?<partial>partial\s+)?(record\s+class|record\s+struct|class|struct|record|interface|enum)\s+(?!where\b)(?<name>\w+)")]
    private static partial Regex TypeStart();
}
