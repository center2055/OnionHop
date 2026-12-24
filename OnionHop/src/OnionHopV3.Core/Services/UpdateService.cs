using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using OnionHopV3.Core.Models;

namespace OnionHopV3.Core.Services;

public static class UpdateService
{
    private const string LatestReleaseUrl = "https://github.com/center2055/OnionHop/releases/latest";
    private const string AllTagsUrl = "https://github.com/center2055/OnionHop.git/info/refs?service=git-upload-pack";

    /// <summary>
    /// Asks GitHub for the newest desktop version with one small request. Null when the answer holds none.
    /// The client must not follow redirects, see OnionHopClient.CreateTorHttpClient.
    /// </summary>
    public static async Task<ReleaseTag?> FindNewestAsync(HttpClient client, bool includePreviews)
    {
        if (!includePreviews)
        {
            // GitHub answers with an empty redirect to the page of the newest release. It is read, not followed.
            using var response = await client.GetAsync(LatestReleaseUrl, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            return ReleaseTag.FromPageUrl(response.Headers.Location?.OriginalString);
        }

        // "latest" never names a preview, and the release feed only has the last 10 entries, half of them Android.
        client.MaxResponseContentBufferSize = 1024 * 1024; // All tags together are about 7 KB.
        var refs = await client.GetStringAsync(AllTagsUrl).ConfigureAwait(false);
        return Newest(Regex.Matches(refs, @"(?<= refs/tags/)\S+").Select(static match => match.Value), includePreviews: true);
    }

    /// <summary>The highest version among the tags. Whatever is not a desktop version is skipped.</summary>
    public static ReleaseTag? Newest(IEnumerable<string?> tags, bool includePreviews) =>
        tags.Select(ReleaseTag.TryParse)
            .Where(release => release != null && (includePreviews || !release.IsPreview))
            .Max();

    /// <summary>The release to tell the user about; null unless it is newer than the running version.</summary>
    public static ReleaseTag? FindNewer(string? newestTag, ReleaseTag? running, bool includePreviews)
    {
        var newest = ReleaseTag.TryParse(newestTag);
        return newest != null && running != null && newest.CompareTo(running) > 0 && (includePreviews || !newest.IsPreview)
            ? newest
            : null;
    }

    /// <summary>Once a day. A time in the future means the clock was set back, so that counts as due too.</summary>
    public static bool IsCheckDue(DateTimeOffset? lastAnswer, DateTimeOffset now) =>
        lastAnswer is not { } last || last > now || now - last >= TimeSpan.FromDays(1);

    /// <summary>
    /// The Android app is released in the same repository, with tags such as android-2. It has versions and notes of
    /// its own, so the desktop app neither offers it as an update nor lists it in its history.
    /// </summary>
    public static bool IsDesktopRelease(string? tag)
        => tag?.TrimStart().StartsWith("android", StringComparison.OrdinalIgnoreCase) != true;

    /// <summary>Parses a version from a tag string (e.g. "v1.2.3").</summary>
    public static Version ParseVersionFromTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
        {
            return new Version(0, 0, 0);
        }

        var clean = tag.Trim().TrimStart('v', 'V');
        var match = Regex.Match(clean, @"\d+(\.\d+){0,3}");
        if (match.Success && Version.TryParse(match.Value, out var version))
        {
            return version;
        }

        return new Version(0, 0, 0);
    }
}
