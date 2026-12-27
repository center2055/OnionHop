using OnionHop.Core.Bridges;
using OnionHop.Core.Bridges.Supply;
using OnionHop.Core.Planning;
using OnionHop.Tests.Guards;

namespace OnionHop.Tests.Bridges.Supply;

public sealed class BundledDataTests
{
    private static readonly string[] OnlyForPeopleAndTests = ["README.md", "bridge-cases.json"];

    /// <summary>A file that is forgotten in the project would only be missed by users in a censored network.</summary>
    [Fact]
    public void Every_file_of_the_data_is_in_the_program_as_it_is()
    {
        var folder = Path.Combine(SourceTree.Desktop, "data");
        var files = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(folder, file).Replace('\\', '/')).Except(OnlyForPeopleAndTests).Order().ToList();
        var program = typeof(BundledData).Assembly;
        Assert.Equal(files, program.GetManifestResourceNames().Order());
        Assert.All(files, name =>
        {
            using var reader = new StreamReader(program.GetManifestResourceStream(name)!);
            Assert.Equal(Data.Read(name), reader.ReadToEnd());
        });
    }

    [Fact]
    public void Without_any_connection_there_is_something_of_everything()
    {
        Assert.All(PublicLists.Kinds, kind => Assert.True(BundledData.Lists.Count(bridge => bridge.Transport == kind) >= PublicLists.Fewest));
        Assert.Superset(new HashSet<Transport> { Transport.Obfs4, Transport.Snowflake, Transport.Meek }, BundledData.BuiltIn.Select(bridge => bridge.Transport).ToHashSet());
        Assert.False(BundledData.Advice.For("IR").IsEmpty);
        Assert.NotEqual(Risk.Unknown, BundledData.Countries.RiskOf("IR"));
        Assert.True(BundledData.AsOf > new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        Assert.Equal(BundledData.AsOf, BundledData.Advice.AsOf);
    }

    [Theory]
    [InlineData("DE", true)]
    [InlineData("de", true)]
    [InlineData("AL", false)]
    [InlineData("AQ", false)]
    [InlineData("", false)]
    public void Only_countries_with_an_exit_count_as_exits_12(string code, bool expected) => Assert.Equal(expected, BundledData.HasExit(code));

    [Fact]
    public void Countries_with_exits_are_in_the_order_of_their_names()
    {
        Assert.True(BundledData.ExitCountries.Length > 30);
        Assert.Equal(BundledData.ExitCountries.Select(country => country.Name).Order(StringComparer.Ordinal), BundledData.ExitCountries.Select(country => country.Name));
        Assert.All(BundledData.ExitCountries, country => Assert.True(country is { Code.Length: 2, Name.Length: > 1, Exits: >= 0 }));
    }
}
