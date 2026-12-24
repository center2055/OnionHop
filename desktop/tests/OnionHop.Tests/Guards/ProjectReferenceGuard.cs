using System.Xml.Linq;

namespace OnionHop.Tests.Guards;

/// <summary>
/// Who may know whom. This way Core cannot use the code for one operating system and can be tested on every machine,
/// and the helper with its administrator rights stays small enough to be read alone. A new project needs a line here.
/// </summary>
public sealed class ProjectReferenceGuard
{
    private static readonly IReadOnlyDictionary<string, string[]> Allowed = new Dictionary<string, string[]>
    {
        ["OnionHop.Tunnel"] = [],
        ["OnionHop.Helper"] = ["OnionHop.Tunnel"],
        ["OnionHop.Core"] = ["OnionHop.Tunnel"],
        ["OnionHop.Platform"] = ["OnionHop.Core"],
        ["OnionHop.App"] = ["OnionHop.Core", "OnionHop.Platform"],
        ["OnionHop.Cli"] = ["OnionHop.Core", "OnionHop.Platform"],
        ["OnionHop.Fetch"] = [],
        ["FakeTor"] = [],
        ["OnionHop.Tests"] = ["OnionHop.Tunnel", "OnionHop.Helper", "OnionHop.Core", "OnionHop.Platform", "OnionHop.Cli", "OnionHop.Fetch", "FakeTor"],
        ["OnionHop.App.Tests"] = ["OnionHop.Core", "OnionHop.App"],
    };

    [Fact]
    public void Projects_reference_only_what_the_table_allows()
    {
        var projects = SourceTree.ReadAll().Where(file => file.EndsWith(".csproj")).ToList();

        Assert.Equal(Allowed.Keys.Order(), projects.Select(project => Path.GetFileNameWithoutExtension(project.Path)).Order());
        Found.Nothing(projects.SelectMany(Find));
    }

    [Fact]
    public void A_wrong_reference_is_found()
    {
        var project = new SourceFile("src/OnionHop.Helper/OnionHop.Helper.csproj", """
            <Project>
              <ItemGroup>
                <ProjectReference Include="../OnionHop.Tunnel/OnionHop.Tunnel.csproj" />
                <ProjectReference Include="..\OnionHop.Core\OnionHop.Core.csproj" />
              </ItemGroup>
            </Project>
            """);

        Assert.Equal(["OnionHop.Helper must not reference OnionHop.Core"], Find(project));
        Assert.Equal(["OnionHop.New is not in the table"], Find(new SourceFile("src/OnionHop.New/OnionHop.New.csproj", "<Project />")));
    }

    private static IEnumerable<string> Find(SourceFile project)
    {
        var name = Path.GetFileNameWithoutExtension(project.Path);
        if (!Allowed.TryGetValue(name, out var allowed))
        {
            return [$"{name} is not in the table"];
        }

        return XDocument.Parse(project.Text).Descendants("ProjectReference")
            .Select(reference => Path.GetFileNameWithoutExtension(reference.Attribute("Include")!.Value.Replace('\\', '/')))
            .Except(allowed)
            .Select(other => $"{name} must not reference {other}");
    }
}
