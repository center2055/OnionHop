using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OnionHop.Tests.SharedData;

/// <summary>
/// desktop/data and the Android app have the same knowledge twice. These tests fail when one copy is changed alone,
/// so that nobody forgets the other one.
/// </summary>
public sealed partial class AndroidCopyTests
{
    private const string Assets = "app/src/main/assets/";
    private const string KotlinTests = "android/core/src/test/kotlin/io/github/center2055/onionhop/core/bridge/";
    private const string Smart = "core/src/main/kotlin/io/github/center2055/onionhop/core/smart/";

    private static readonly string Repository = FindRepository();

    public static TheoryData<string, string> SameFiles => new()
    {
        { "circumvention-map.json", Assets + "bridges/map.json" },
        { "bridges/builtin.txt", Assets + "bridges/builtin.txt" },
        { "bridges/obfs4.txt", Assets + "bridges/obfs4.txt" },
        { "bridges/webtunnel.txt", Assets + "bridges/webtunnel.txt" },
    };

    /// <summary>
    /// Both sides as they were when somebody last looked at the difference, as the start of their SHA-256, and why they
    /// may differ. After a change of one side look at the other one, then write down the new value.
    /// </summary>
    public static TheoryData<string, string, string, string, string> WantedDifferences => new()
    {
        {
            "exit-countries.json", "383389efb60596c1", Assets + "exit-countries.json", "3569c121e168c005",
            "The desktop copy was counted on 2026-12-24, the Android one on 2026-12-12."
        },
        {
            "bridges/vanilla.txt", "f40728025f40e156", Assets + "bridges/vanilla.txt", "missing",
            "The Android app of this branch cannot use plain bridges yet."
        },
    };

    /// <summary>
    /// The cases are the same, but one side is data and the other one code. After a change of a Kotlin test look whether
    /// bridge-cases.json needs it too, and the other way round, then write down the new value.
    /// </summary>
    public static TheoryData<string, string> BridgeCases => new()
    {
        { "desktop/data/bridge-cases.json", "907176c19a6ec56f" },
        { KotlinTests + "BridgeValidatorTest.kt", "0055a5bf7c95ee2c" },
        { KotlinTests + "BridgeParserTest.kt", "d23a7a0917e73235" },
        { KotlinTests + "BridgeTextTest.kt", "a2be180c92b06804" },
        { KotlinTests + "BridgeListTest.kt", "a9aa2d7a8b9e4489" },
        { KotlinTests + "FrontRulesTest.kt", "11c1552373b4d9df" },
    };

    [Theory]
    [MemberData(nameof(SameFiles))]
    public void Both_copies_are_the_same(string desktop, string android) =>
        Assert.True(Desktop(desktop) == Android(android), $"desktop/data/{desktop} and android/{android} are not the same any more.");

    [Theory]
    [MemberData(nameof(WantedDifferences))]
    public void A_wanted_difference_is_still_the_one_somebody_looked_at(string desktop, string desktopHash, string android, string androidHash, string reason)
    {
        Assert.NotEmpty(reason);
        Assert.Equal((desktop, desktopHash), (desktop, StartOfHash(Desktop(desktop))));
        Assert.Equal((android, androidHash), (android, StartOfHash(Android(android))));
        Assert.NotEqual(desktopHash, androidHash);
    }

    [Theory]
    [MemberData(nameof(BridgeCases))]
    public void The_bridge_cases_and_the_Kotlin_tests_are_changed_together(string file, string hash) =>
        Assert.Equal((file, hash), (file, StartOfHash(Read(Path.Combine(Repository, file)))));

    [Fact]
    public void Every_data_file_is_compared()
    {
        var folder = Path.Combine(Repository, "desktop", "data");
        var present = Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(folder, f).Replace('\\', '/'));
        var compared = SameFiles.Select(row => row.Data.Item1).Concat(WantedDifferences.Select(row => row.Data.Item1))
            .Append("countries.json").Append("bridge-cases.json").Append("isrg-root-x1.pem");

        Assert.Equal(present.Where(f => f != "README.md").Order(StringComparer.Ordinal), compared.Distinct().Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Both_apps_know_the_same_countries()
    {
        var zones = TimeZonesOfAndroid();
        var profiles = (
            from Match @group in CountryGroup().Matches(Android(Smart + "Risk.kt")!)
            let order = @group.Groups["order"].Value.Split(", ").Select(NameInBridgeLine)
            from Match country in Quoted().Matches(@group.Groups["countries"].Value)
            select Describe(country.Groups[1].Value, @group.Groups["risk"].Value, order, zones[country.Groups[1].Value])).ToList();
        var known = profiles.Select(p => p[..2]).ToHashSet();
        var neighbours = zones.Keys.Where(c => !known.Contains(c)).Select(c => Describe(c, "UNKNOWN", [], zones[c]));

        Assert.NotEmpty(profiles);
        Assert.Equal(
            profiles.Concat(neighbours).Order(StringComparer.Ordinal),
            Countries().Select(c => Describe(c.Code, c.Risk, c.Order, c.TimeZones)).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Where_Tors_map_lists_a_country_its_order_comes_first()
    {
        var countries = Countries().ToDictionary(c => c.Code);
        using var map = JsonDocument.Parse(Desktop("circumvention-map.json")!);
        foreach (var country in map.RootElement.EnumerateObject())
        {
            var order = country.Value.GetProperty("settings").EnumerateArray()
                .Select(s => s.GetProperty("bridges").GetProperty("type").GetString()!)
                .Where(type => type != "meek-azure") // The same as meek for lyrebird, and there twice.
                .Select(NameInBridgeLine).ToList();
            Assert.Equal(order, countries[country.Name.ToUpperInvariant()].Order.Take(order.Count));
        }
    }

    private static List<Country> Countries() =>
        JsonSerializer.Deserialize<List<Country>>(Desktop("countries.json")!, JsonSerializerOptions.Web)!;

    private static Dictionary<string, string[]> TimeZonesOfAndroid() => ZonesOfCountry().Matches(Android(Smart + "TimeZones.kt")!).ToDictionary(
        m => m.Groups["country"].Value,
        m => string.Concat(Quoted().Matches(m.Groups["zones"].Value).Select(q => q.Groups[1].Value)).Split(' '));

    private static string Describe(string code, string risk, IEnumerable<string> order, IEnumerable<string> zones) =>
        $"{code} {risk.ToUpperInvariant()} [{string.Join(' ', order)}] {string.Join(' ', zones)}";

    private static string NameInBridgeLine(string name) => name.ToLowerInvariant() is "meek" ? "meek_lite" : name.ToLowerInvariant();

    private static string? Desktop(string name) => Read(Path.Combine(Repository, "desktop", "data", name));

    private static string? Android(string name) => Read(Path.Combine(Repository, "android", name));

    /// <summary>Null for a missing file. Git writes other line ends on Windows, they do not count.</summary>
    private static string? Read(string path) => File.Exists(path) ? File.ReadAllText(path).ReplaceLineEndings("\n") : null;

    private static string StartOfHash(string? text) =>
        text is null ? "missing" : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];

    private static string FindRepository()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "desktop", "OnionHop.slnx"))) folder = folder.Parent;
        return folder?.FullName ?? throw new DirectoryNotFoundException("The tests have to run inside of the repository.");
    }

    private sealed record Country(string Code, string Risk, string[] Order, string[] TimeZones);

    [GeneratedRegex(@"CountryGroup\(\s*Risk\.(?<risk>\w+),\s*listOf\((?<order>[^)]*)\),\s*(?<countries>[^)]*)\)")]
    private static partial Regex CountryGroup();

    [GeneratedRegex(@"""(?<country>[A-Z]{2})"" to (?<zones>""[^""]*""(?:\s*\+\s*""[^""]*"")*)")]
    private static partial Regex ZonesOfCountry();

    [GeneratedRegex("\"([^\"]*)\"")]
    private static partial Regex Quoted();
}
