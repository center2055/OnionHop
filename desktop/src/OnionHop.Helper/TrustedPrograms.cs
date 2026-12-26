using System.Text.Json;
using System.Text.Json.Serialization;

namespace OnionHop.Helper;

/// <summary>
/// The programs that the helper starts, with their SHA-256. The list is built into it from versions.json, so a file beside
/// it can say nothing about itself.
/// </summary>
internal static class TrustedPrograms
{
    /// <summary>Where the packages keep the programs of the tunnel.</summary>
    public const string Folder = "vpn/";

    /// <summary>The name of each file and its checksum in small letters.</summary>
    /// <param name="system">As in versions.json, such as "win-x64".</param>
    public static IReadOnlyDictionary<string, string> Of(string system)
    {
        using var list = typeof(TrustedPrograms).Assembly.GetManifestResourceStream("versions.json")!;
        return Read(list, system);
    }

    internal static IReadOnlyDictionary<string, string> Read(Stream list, string system) =>
        JsonSerializer.Deserialize(list, TrustedJson.Default.Listed)!.Downloads
            .Where(download => download.System == system)
            .SelectMany(download => download.Files)
            .Where(file => file.Sha256 is not null && file.To.StartsWith(Folder, StringComparison.Ordinal))
            .ToDictionary(file => file.To[Folder.Length..], file => file.Sha256!);

    internal sealed record Listed(IReadOnlyList<ListedDownload> Downloads);

    internal sealed record ListedDownload(string System, IReadOnlyList<ListedFile> Files);

    internal sealed record ListedFile(string To, string? Sha256 = null);
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(TrustedPrograms.Listed))]
internal sealed partial class TrustedJson : JsonSerializerContext;
