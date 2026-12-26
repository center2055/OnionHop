using System.Text.Json;

namespace OnionHop.Fetch;

/// <summary>What versions.json says: every program that a package of OnionHop carries, and where it comes from.</summary>
public sealed record ProgramList(
    IReadOnlyList<BundledProgram> Programs,
    IReadOnlyList<Download> Downloads,
    IReadOnlyList<Build> Builds)
{
    // A word that is unknown, missing or there twice is most likely a mistake, so it is an error.
    private static readonly JsonSerializerOptions Strict = new(JsonSerializerOptions.Strict) { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static ProgramList Parse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<ProgramList>(json, Strict) ?? throw new FetchException("The list is empty.");
        }
        catch (JsonException e)
        {
            throw new FetchException($"The list cannot be read: {e.Message}");
        }
    }

    public IReadOnlyList<string> Systems => [.. Downloads.Select(d => d.System).Distinct()];

    public IReadOnlyList<Download> DownloadsFor(string system)
    {
        IReadOnlyList<Download> found = [.. Downloads.Where(d => d.System == system)];
        return found.Count > 0
            ? found
            : throw new FetchException($"There is no system '{system}' in the list, only {string.Join(", ", Systems)}.");
    }

    public IReadOnlyList<(Build Build, BuildTarget Target)> BuildsFor(string system) =>
        [.. from build in Builds from target in build.Targets where target.System == system select (build, target)];
}

/// <summary>
/// One program or library and its licence. The licence address leads to the text as its makers publish it, the source
/// address to the code, for people who read the licences in OnionHop.
/// </summary>
public sealed record BundledProgram(string Name, string Version, string Licence, string LicenceAddress, string Source);

/// <summary>
/// An archive from the makers of a program. All addresses lead to the same file; Tor keeps old versions only at the
/// second one. Packages are "app" and "cli", the kinds of packages that carry these files.
/// </summary>
public sealed record Download(
    string System,
    IReadOnlyList<string> Addresses,
    string Sha256,
    IReadOnlyList<string> Packages,
    IReadOnlyList<ArchivedFile> Files);

/// <summary>
/// A file of an archive and its place in the folder of the bundled programs. Both use forward slashes. The helper runs
/// the programs of the tunnel as administrator, so those have a checksum of their own, which is built into it.
/// </summary>
public sealed record ArchivedFile(string From, string To, string Program, bool Executable = false, string? Sha256 = null);

/// <summary>A program that nobody offers ready to run.</summary>
public sealed record Build(
    string Program,
    string Reason,
    IReadOnlyList<BuildSource> Sources,
    IReadOnlyList<BuildTarget> Targets);

/// <summary>A git repository at a commit, or an archive with its checksum.</summary>
public sealed record BuildSource(string Address, string? Commit = null, string? Sha256 = null);

/// <summary>
/// What a build has to put into the folder of the bundled programs, and how. The commands are for one bash, started
/// where all sources lie: a repository under its own name, an archive unpacked. {folder} stands for the folder of the
/// bundled programs.
/// </summary>
public sealed record BuildTarget(
    string System,
    IReadOnlyList<string> Packages,
    IReadOnlyList<string> Files,
    IReadOnlyList<string> Commands);
