using System.Collections.Immutable;
using System.Text.Json;
using OnionHop.Core.Bridges;

namespace OnionHop.Tests.Bridges;

public sealed class BridgeCodeTests
{
    private static readonly ImmutableArray<string> Lists = ["builtin", "obfs4", "webtunnel", "vanilla"];

    /// <summary>The Android app takes the lines out of the quotes and undoes no escapes, so not even a plus may have one.</summary>
    [Fact]
    public void Is_written_exactly_as_the_Android_app_reads_it()
    {
        var known = SharedCases.All.Texts.Single(text => text.Text.StartsWith("[\"obfs4", StringComparison.Ordinal) && text.Text.Contains("\",\"", StringComparison.Ordinal));

        Assert.Equal(known.Text, Assert.Single(BridgeCode.Write([.. known.Bridges.Select(Sample.Line)])));
    }

    [Fact]
    public void Comes_back_as_the_same_bridges_and_is_JSON_for_other_apps()
    {
        var lines = BridgeList.Read(string.Join('\n', Lists.Select(name => Data.Read($"bridges/{name}.txt"))))
            .Append(Sample.Line($"webtunnel [2001:db8::1]:443 {Sample.Fingerprint} url=https://a.example/it's?a=1&b=2 ver=0.0.3")).ToList();

        var codes = BridgeCode.Write(lines);

        Assert.True(lines.Count > 150);
        Assert.Equal(lines, codes.SelectMany(code => BridgeText.Read(code)).Select(check => Assert.IsType<BridgeCheck.Valid>(check).Line));
        Assert.Equal(lines.Select(line => line.Raw), codes.SelectMany(code => JsonSerializer.Deserialize<string[]>(code)!));
    }

    [Fact]
    public void Holds_so_few_lines_that_a_phone_can_read_it()
    {
        var lines = Enumerable.Range(1, 7).Select(i => Sample.Line(Sample.Obfs4(i))).Concat(BridgeList.Read(Data.Read("bridges/builtin.txt"))).ToList();

        var codes = BridgeCode.Write(lines);

        Assert.All(codes, code =>
        {
            var count = BridgeText.Read(code).Length;
            Assert.InRange(count, 1, 3);
            Assert.True(count == 1 || code.Length <= 600, $"{count} lines in {code.Length} bytes");
        });
        Assert.Equal([3, 3], codes.Take(2).Select(code => BridgeText.Read(code).Length));
    }

    [Fact]
    public void The_longest_line_has_a_code_of_its_own()
    {
        var start = $"webtunnel [2001:0db8:0000:0000:0000:0000:0000:0001]:65535 {Sample.Fingerprint} ver=0.0.3 url=https://a.example/";
        var longest = Sample.Line(start + new string('x', BridgeArguments.MostBytes - start[start.IndexOf("ver=", StringComparison.Ordinal)..].Length));

        Assert.Equal([$"[\"{longest.Raw}\"]", $"[\"{Sample.Obfs4()}\"]"], BridgeCode.Write([longest, Sample.Line(Sample.Obfs4())]));
        Assert.True(longest.Raw.Length > 600);
    }

    [Fact]
    public void Without_bridges_there_is_no_code() => Assert.Empty(BridgeCode.Write([]));
}
