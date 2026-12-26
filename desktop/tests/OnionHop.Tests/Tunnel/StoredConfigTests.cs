using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using OnionHop.Tests.Guards;
using OnionHop.Tunnel;
using OnionHop.Tunnel.SingBox;

namespace OnionHop.Tests.Tunnel;

/// <summary>
/// The configuration of every case as a file, so that each change of a rule can be seen and read. To write them anew, run
/// these tests once with ONIONHOP_WRITE_CONFIGS=1 and look at the difference in git before you commit it.
/// </summary>
public sealed class StoredConfigTests
{
    private static readonly string Folder = Path.Combine(SourceTree.Desktop, "tests", "OnionHop.Tests", "Tunnel", "configs");

    public static TheoryData<string> Cases => [.. TunnelCases.All.Keys];

    [Theory]
    [MemberData(nameof(Cases))]
    public void A_plan_becomes_the_stored_configuration(string name)
    {
        var (plan, environment) = TunnelCases.All[name];
        Assert.Null(PlanCheck.Check(plan));
        var file = Path.Combine(Folder, name + ".json");
        var built = Readable(JsonNode.Parse(SingBoxConfig.Build(plan, environment)), depth: 0) + "\n";
        if (Environment.GetEnvironmentVariable("ONIONHOP_WRITE_CONFIGS") == "1") File.WriteAllText(file, built);

        Assert.True(File.Exists(file), $"{file} is missing. Set ONIONHOP_WRITE_CONFIGS=1 to write it.");
        var stored = File.ReadAllText(file).ReplaceLineEndings("\n");
        Assert.True(stored == built, $"{name} has changed.\n{string.Join('\n', Difference(stored.Split('\n'), built.Split('\n')))}");
    }

    [Fact]
    public void Every_stored_file_belongs_to_a_case() =>
        Assert.Equal(TunnelCases.All.Keys.Order(), Directory.EnumerateFiles(Folder).Select(Path.GetFileNameWithoutExtension).Order());

    [Fact]
    public void A_difference_names_the_lines_that_went_and_came() =>
        Assert.Equal(["- b", "+ x", "+ y"], Difference(["a", "b", "c"], ["a", "x", "y", "c"]));

    private static IEnumerable<string> Difference(string[] stored, string[] built) =>
        [.. stored.Except(built).Select(line => $"- {line.Trim()}"), .. built.Except(stored).Select(line => $"+ {line.Trim()}")];

    /// <summary>One line for each rule, server and way out.</summary>
    private static string Readable(JsonNode? node, int depth)
    {
        var (open, parts, close) = node switch
        {
            JsonObject item => ("{", item.Select(field => $"\"{field.Key}\": {Readable(field.Value, depth + 1)}").ToList(), "}"),
            JsonArray list => ("[", list.Select(entry => Readable(entry, depth + 1)).ToList(), "]"),
            _ => (node!.ToJsonString(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }), [], ""),
        };
        if (parts.Count == 0) return open + close;

        // The groups of the file and the lists of rules in them.
        var inLines = node is JsonObject ? depth < 2 && node.Parent is not JsonArray : depth < 3 && node is JsonArray list2 && list2[0] is JsonObject;
        var indent = new string(' ', 2 * depth);
        return inLines ? $"{open}\n{string.Join(",\n", parts.Select(part => $"{indent}  {part}"))}\n{indent}{close}"
            : node is JsonObject ? $"{open} {string.Join(", ", parts)} {close}"
            : open + string.Join(", ", parts) + close;
    }
}
