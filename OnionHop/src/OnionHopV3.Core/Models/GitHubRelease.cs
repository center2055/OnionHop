using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace OnionHopV3.Core.Models;

internal sealed class GitHubRelease
{
    [JsonPropertyName("assets")]
    public List<GitHubAsset>? Assets { get; set; }
}

internal sealed class GitHubAsset
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("browser_download_url")]
    public string? BrowserDownloadUrl { get; set; }

    /// <summary>GitHub's own checksum for the asset, "sha256:&lt;hex&gt;". Used to verify downloads.</summary>
    [JsonPropertyName("digest")]
    public string? Digest { get; set; }
}
