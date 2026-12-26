using System.Collections.Immutable;
using System.Text.RegularExpressions;
using OnionHop.Core.Import;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;
using OnionHop.Tests.Fakes;
using OnionHop.Tests.Import;

namespace OnionHop.Tests.Guards;

/// <summary>
/// No setting of 3.x is forgotten: each is either read by the import or listed as dropped. This class goes together with the
/// folder OnionHop/.
/// </summary>
public sealed partial class OldSettingsGuard
{
    [Fact]
    public void Every_setting_of_the_old_program_is_imported_or_dropped_with_a_reason()
    {
        var names = Names(File.ReadAllText(Path.Combine(SourceTree.Repository, "OnionHop", "src", "OnionHopV3.Core", "Models", "UserSettings.cs")));
        var asked = AskedByTheImport();
        var dropped = DroppedSettings.All.Select(setting => setting.Name).ToList();

        Assert.True(names.Count >= 94, $"Only {names.Count} settings found.");
        Found.Nothing(Mistakes(names, asked, dropped));

        // What older versions had besides these.
        Assert.All(ImportLab.Versions, version => Assert.Empty(OldSettings.Parse(ImportLab.Sample(version))!.Keys.Except(names)));
    }

    [Fact]
    public void A_forgotten_setting_is_found()
    {
        var names = Names("""
            public bool AutoConnect { get; set; }
            public string? New { get; set; }
            public int? Both { get; set; }
            public DateTimeOffset? Gone { get; set; }
            public List<string>? Rules { get; set; } = [];
            public required Dictionary<string, int[]> Weights { get; init; }
            // public bool Comment { get; set; }
            public static bool Shared { get; set; }
            public bool Computed => true;
            public static UserSettings Load() => new();
            """);

        Assert.Equal(["AutoConnect", "New", "Both", "Gone", "Rules", "Weights"], names);
        Assert.Equal(
            ["New is neither imported nor dropped", "Both is imported and dropped", "Older is not in 3.x"],
            Mistakes(names, ["AutoConnect", "Both", "Rules"], ["Gone", "Both", "Weights", "Older"]));
    }

    private static List<string> Names(string source) => [.. Property().Matches(source).Select(match => match.Groups["name"].Value)];

    private static IEnumerable<string> Mistakes(IReadOnlyCollection<string> names, IReadOnlyCollection<string> asked, IReadOnlyCollection<string> dropped) =>
    [
        .. names.Except(asked).Except(dropped).Select(name => $"{name} is neither imported nor dropped"),
        .. dropped.Intersect(asked).Select(name => $"{name} is imported and dropped"),
        .. asked.Concat(dropped).Except(names).Select(name => $"{name} is not in 3.x"),
    ];

    private static IReadOnlyCollection<string> AskedByTheImport()
    {
        var old = new OldSettings(OldSettings.Parse(ImportLab.Sample("3.13"))!, SystemKind.Windows, new FakeSecretProtection(), ImmutableArray<string>.Empty);
        foreach (var setting in SettingsRegistry.All) setting.FromV3(old);
        return old.Asked;
    }

    [GeneratedRegex(@"^\s*public (?!static )[^(){};]+ (?<name>\w+) \{ get; (set|init); \}", RegexOptions.Multiline)]
    private static partial Regex Property();
}
