using System.Globalization;
using System.Text.RegularExpressions;
using OnionHop.Core.Settings;

namespace OnionHop.App.Updates;

/// <summary>How finished a version is, from the least to the most.</summary>
internal enum VersionStage
{
    Alpha,
    Beta,
    Preview,
    Candidate,
    Finished,
}

/// <summary>
/// The version in the tag of a release. Only the exact form counts: "v4.0", "v4.0.1" or "v4.1.0-beta.2". The Android app is
/// released in the same repository, and in 3.13 one of its tags was an update for the desktop.
/// </summary>
internal sealed partial record AppVersion(Version Number, VersionStage Stage, int Step) : IComparable<AppVersion>
{
    /// <summary>3.99.x are the previews of 4.0, without a word in the tag.</summary>
    private const int MinorOfPreviews = 99;

    /// <summary>Null: no version of the desktop.</summary>
    public static AppVersion? Parse(string tag)
    {
        if (Form().Match(tag) is not { Success: true } match) return null;
        var numbers = match.Groups[1].Value.Split('.').Select(part => int.Parse(part, CultureInfo.InvariantCulture)).Concat([0, 0]).Take(4).ToArray();

        // 4.1 and 4.1.0 are the same version, but not for the type Version.
        var number = new Version(numbers[0], numbers[1], numbers[2], numbers[3]);
        var stage = match.Groups[2].Value switch
        {
            "" when number.Minor != MinorOfPreviews => VersionStage.Finished,
            "alpha" => VersionStage.Alpha,
            "beta" => VersionStage.Beta,
            "rc" => VersionStage.Candidate,
            _ => VersionStage.Preview,
        };
        return new AppVersion(number, stage, match.Groups[3].Success ? int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture) : 0);
    }

    /// <summary>What somebody hears of who has chosen nothing: whoever runs a preview wants the next one too.</summary>
    public static UpdateChannel ChannelOf(string own) => Parse(own) is null or { Stage: VersionStage.Finished } ? UpdateChannel.Stable : UpdateChannel.Preview;

    /// <summary>The newest release that this user wants to hear of. Null: this is the newest one.</summary>
    /// <param name="own">The version that runs, as in a tag.</param>
    /// <param name="tags">All tags of the repository, also those that are no version of the desktop.</param>
    /// <param name="channel">Unfinished versions are only for people who have chosen them.</param>
    public static string? Newer(string own, IEnumerable<string> tags, UpdateChannel channel)
    {
        if (Parse(own) is not { } mine) return null;
        return tags
            .Select(tag => (Tag: tag, Version: Parse(tag)))
            .Where(release => release.Version is { } version && version.CompareTo(mine) > 0 && (version.Stage == VersionStage.Finished || channel == UpdateChannel.Preview))
            .OrderByDescending(release => release.Version)
            .Select(release => release.Tag)
            .FirstOrDefault();
    }

    public int CompareTo(AppVersion? other) =>
        other is null ? 1 : (Number, Stage, Step).CompareTo((other.Number, other.Stage, other.Step));

    [GeneratedRegex(@"\Av([0-9]{1,4}(?:\.[0-9]{1,4}){1,3})(?:-(alpha|beta|preview|pre|rc)(?:\.?([0-9]{1,4}))?)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex Form();
}
