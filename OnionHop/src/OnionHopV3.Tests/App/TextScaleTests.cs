using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using OnionHopV3.App.Services;
using Xunit;

namespace OnionHopV3.Tests.App;

public sealed class TextScaleTests
{
    [Theory]
    [InlineData(null, 100)]
    [InlineData(100, 100)]
    [InlineData(130, 130)]
    [InlineData(150, 150)]
    [InlineData(120, 100)]
    [InlineData(400, 100)]
    public void Only_the_offered_steps_are_accepted(int? stored, int expected)
    {
        Assert.Equal(expected, TextScale.Normalize(stored));
    }

    [Fact]
    public void Every_fixed_font_size_in_the_markup_goes_through_a_scalable_resource()
    {
        var app = FindAppSourceDirectory();
        var fixedSizes = Directory.EnumerateFiles(app, "*.axaml", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") &&
                           !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") &&
                           Path.GetFileName(path) != "MainWindow.axaml") // caption button glyphs stay fixed
            .SelectMany(path => Regex.Matches(File.ReadAllText(path), @"FontSize=""\d+""|Property=""FontSize"" Value=""\d+""")
                .Select(m => $"{Path.GetFileName(path)}: {m.Value}"))
            .ToList();

        Assert.Empty(fixedSizes);
    }

    [Fact]
    public void Every_resource_the_markup_uses_has_a_default()
    {
        var app = FindAppSourceDirectory();
        var theme = File.ReadAllText(Path.Combine(app, "Styles", "V3Theme.axaml"));
        var used = Directory.EnumerateFiles(app, "*.axaml", SearchOption.AllDirectories)
            .SelectMany(path => Regex.Matches(File.ReadAllText(path), @"OhFontSize(\d+)\}").Select(m => int.Parse(m.Groups[1].Value)))
            .Distinct();

        Assert.All(used, size =>
        {
            Assert.Contains(size, TextScale.BaseSizes);
            Assert.Contains($"x:Key=\"OhFontSize{size}\">{size}<", theme);
        });
    }

    private static string FindAppSourceDirectory()
    {
        for (var dir = new DirectoryInfo(System.AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "OnionHopV3.App");
            if (File.Exists(Path.Combine(candidate, "OnionHopV3.App.csproj")))
            {
                return candidate;
            }

            candidate = Path.Combine(dir.FullName, "OnionHop", "src", "OnionHopV3.App");
            if (File.Exists(Path.Combine(candidate, "OnionHopV3.App.csproj")))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("OnionHopV3.App sources not found.");
    }
}
