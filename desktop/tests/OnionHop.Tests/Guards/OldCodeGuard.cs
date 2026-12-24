using System.Text.RegularExpressions;

namespace OnionHop.Tests.Guards;

/// <summary>V4 uses nothing of 3.x, so that the folder OnionHop/ can be deleted on the day 4.0 is released.</summary>
public sealed partial class OldCodeGuard
{
    [Fact]
    public void Nothing_uses_the_folder_of_the_old_program() =>
        Found.Nothing(SourceTree.ReadAll().Where(file => !file.IsGuard && !file.EndsWith(".md")).SelectMany(Find));

    [Theory]
    [InlineData("""<ProjectReference Include="../../../OnionHop/src/OnionHopV3.Core/OnionHopV3.Core.csproj" />""")]
    [InlineData("""<Compile Include="..\..\OnionHop\src\A.cs" />""")]
    [InlineData("using OnionHopV3.Core.Services;")]
    [InlineData("cp ../OnionHop/tor/geoip .")]
    [InlineData("""var old = Path.Combine(repository, "OnionHop", "src");""")]
    public void A_wrong_line_is_found(string line) =>
        Assert.Equal(["src/a.txt:2"], Find(new SourceFile("src/a.txt", "fine\n" + line)));

    /// <summary>A folder with the same name is part of the paths on the computers of the users.</summary>
    [Theory]
    [InlineData("""var folder = Path.Combine(data, "OnionHop", "tor");""")]
    [InlineData("OnionHop/core/4.0/OnionHopHelper")]
    [InlineData("Assert.Equal(\"OnionHopV3.Cli\", name);")]
    public void A_right_line_is_left_alone(string line) => Assert.Empty(Find(new SourceFile("src/a.txt", line)));

    private static IEnumerable<string> Find(SourceFile file) =>
        OldCode().Matches(file.Text).Select(match => $"{file.Path}:{CSharpText.LineAt(file.Text, match.Index)}");

    [GeneratedRegex(@"\.\.[\\/]OnionHop[\\/]|\bOnionHop([\\/]|""\s*,\s*"")src\b|\busing\s+(static\s+)?OnionHopV[23]\.")]
    private static partial Regex OldCode();
}
