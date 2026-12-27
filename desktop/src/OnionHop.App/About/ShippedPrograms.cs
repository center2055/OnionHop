using System.Collections.Immutable;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using OnionHop.Core.Runtime;

namespace OnionHop.App.About;

/// <summary>The programs in the folder of OnionHop, with the versions from versions.json, which also decides what is packed.</summary>
internal static class ShippedPrograms
{
    private const string App = "app";
    private const string Licences = "licences/";

    /// <summary>This computer, as versions.json writes it.</summary>
    public static string Here { get; } =
        $"{Systems.Current switch { SystemKind.Windows => "win", SystemKind.MacOS => "osx", _ => "linux" }}-{RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()}";

    /// <param name="name">As it stands in versions.json.</param>
    public static string VersionOf(string name) => Read().Programs.First(program => program.Name == name).Version;

    /// <summary>What is in the package for one system.</summary>
    /// <param name="system">For example win-x64.</param>
    public static ImmutableArray<ShippedPart> Of(string system)
    {
        var all = Read();
        var files = all.Downloads.Where(download => download.System == system && download.Packages.Contains(App)).SelectMany(download => download.Files)
            .Concat(all.Builds.SelectMany(build => build.Targets.Where(target => target.System == system && target.Packages.Contains(App)).SelectMany(target => target.Files.Select(file => new PackedFile(file, build.Program)))))
            .ToLookup(file => file.Program, file => file.To);
        return
        [
            .. all.Programs.Where(program => files.Contains(program.Name)).Select(program => new ShippedPart(program.Name, program.Version, program.Licence)
            {
                File = files[program.Name].FirstOrDefault(file => file.StartsWith(Licences, StringComparison.Ordinal)),
                Website = new Uri(program.LicenceAddress),
            }),
        ];
    }

    private static VersionsFile Read()
    {
        using var stream = typeof(ShippedPrograms).Assembly.GetManifestResourceStream("versions")!;
        return JsonSerializer.Deserialize(stream, VersionsJson.Default.VersionsFile)!;
    }
}

internal sealed record VersionsFile(IReadOnlyList<ProgramLine> Programs, IReadOnlyList<DownloadLine> Downloads, IReadOnlyList<BuildLine> Builds);

internal sealed record ProgramLine(string Name, string Version, string Licence, string LicenceAddress);

internal sealed record DownloadLine(string System, IReadOnlyList<string> Packages, IReadOnlyList<PackedFile> Files);

internal sealed record PackedFile(string To, string Program);

internal sealed record BuildLine(string Program, IReadOnlyList<BuildTarget> Targets);

internal sealed record BuildTarget(string System, IReadOnlyList<string> Packages, IReadOnlyList<string> Files);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(VersionsFile))]
internal sealed partial class VersionsJson : JsonSerializerContext;
