using System.Text.RegularExpressions;
using OnionHop.Core;
using OnionHop.Core.Settings;

namespace OnionHop.App.Updates;

/// <summary>Reads the tags of the releases from GitHub, without an account and without its limit for questions.</summary>
internal static partial class ReleaseList
{
    /// <summary>The page of the newest finished release only leads on to the address with its tag.</summary>
    private static readonly Uri Latest = new($"{Contracts.Releases.Repository}/releases/latest");

    private static readonly Uri AllTags = new($"{Contracts.Releases.Repository}.git/info/refs?service=git-upload-pack");

    private static readonly string PageOfTag = $"{Contracts.Releases.Repository}/releases/tag/";

    /// <summary>Many times more than all tags need.</summary>
    private const int MostBytes = 1_000_000;

    public static async Task<IReadOnlyList<string>> ReadAsync(HttpMessageHandler web, UpdateChannel channel, CancellationToken cancel)
    {
        using var client = new HttpClient(web) { Timeout = Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = MostBytes };
        if (channel == UpdateChannel.Stable)
        {
            using var answer = await client.GetAsync(Latest, HttpCompletionOption.ResponseHeadersRead, cancel);
            if (answer.Headers.Location is not { } place || TagIn(place) is not { } tag) throw new HttpRequestException("GitHub did not name a release.");

            // The newest one can be one of the Android app.
            if (AppVersion.Parse(tag) is not null) return [tag];
        }

        return TagsIn(await client.GetStringAsync(AllTags, cancel));
    }

    /// <summary>For the browser of the user. Whatever a server says, it leads to a release of this repository.</summary>
    public static Uri PageOf(string tag) => new(PageOfTag + tag);

    internal static string? TagIn(Uri place) =>
        place.IsAbsoluteUri && place.AbsoluteUri.StartsWith(PageOfTag, StringComparison.Ordinal) ? place.AbsoluteUri[PageOfTag.Length..] : null;

    internal static IReadOnlyList<string> TagsIn(string refs) => [.. Tag().Matches(refs).Select(match => match.Groups[1].Value).Distinct()];

    [GeneratedRegex(@"refs/tags/([A-Za-z0-9._-]{1,60})")]
    private static partial Regex Tag();
}
