using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace OnionHopV3.Core.Models;

/// <summary>
/// The tag of a desktop release, such as v3.14 or v4.0-beta.1. Nothing else gets through: no tag of the Android
/// app, and above all no address. The link to the release is built here and never taken from the network.
/// </summary>
public sealed class ReleaseTag : IComparable<ReleaseTag>
{
    private const string PageBase = "https://github.com/center2055/OnionHop/releases/tag/";

    // [0-9] because \d also takes digits of other scripts, \z because $ would let a line break pass at the end.
    private static readonly Regex Pattern = new(
        @"\Av([0-9]{1,4}(?:\.[0-9]{1,4}){1,3})(?:-(alpha|beta|preview|pre|rc)(?:\.?([0-9]{1,4}))?)?\z",
        RegexOptions.CultureInvariant);

    private readonly Version _version;
    private readonly string _stage;
    private readonly int _stageNumber;

    private ReleaseTag(string tag, Version version, string stage, int stageNumber)
    {
        Tag = tag;
        _version = version;
        _stage = stage;
        _stageNumber = stageNumber;
    }

    public string Tag { get; }
    public string Number => Tag[1..];
    public string PageUrl => PageBase + Tag;
    public bool IsPreview => _stage.Length > 0;

    public static ReleaseTag? TryParse(string? tag)
    {
        var match = Pattern.Match(tag ?? string.Empty);
        if (!match.Success)
        {
            return null;
        }

        // Always four parts, so that v3.14 and v3.14.0 are the same version.
        var parts = match.Groups[1].Value.Split('.').Select(ParseNumber).Concat([0, 0, 0]).ToArray();
        return new ReleaseTag(
            match.Value,
            new Version(parts[0], parts[1], parts[2], parts[3]),
            match.Groups[2].Value,
            match.Groups[3].Success ? ParseNumber(match.Groups[3].Value) : 0);
    }

    /// <summary>The release whose page this is; null for any other address.</summary>
    public static ReleaseTag? FromPageUrl(string? url) =>
        url != null && url.StartsWith(PageBase, StringComparison.Ordinal) ? TryParse(url[PageBase.Length..]) : null;

    /// <summary>By version, then a finished release over its previews, then alpha, beta, pre, preview, rc.</summary>
    public int CompareTo(ReleaseTag? other)
    {
        if (other is null)
        {
            return 1;
        }

        var order = _version.CompareTo(other._version);
        if (order == 0)
        {
            order = other.IsPreview.CompareTo(IsPreview);
        }

        if (order == 0)
        {
            order = string.CompareOrdinal(_stage, other._stage);
        }

        return order != 0 ? order : _stageNumber.CompareTo(other._stageNumber);
    }

    private static int ParseNumber(string digits) => int.Parse(digits, CultureInfo.InvariantCulture);
}
