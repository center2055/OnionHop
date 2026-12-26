using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace OnionHop.Core.Bridges;

/// <summary>The parts of a bridge line as written. Nothing here is checked yet, that is the work of the validator.</summary>
internal sealed record BridgeParts(string Kind, Endpoint? Endpoint, string? Fingerprint, ImmutableArray<string> Arguments);

/// <summary>Splits one line into its parts and forgives everything that people and web pages do to bridge lines.</summary>
internal static partial class BridgeParser
{
    /// <summary>Tor itself has no word for a bridge without disguise.</summary>
    public const string PlainKind = "vanilla";

    /// <summary>Decodes HTML and drops invisible characters, such as a byte order mark or the marks of right-to-left text.</summary>
    public static string Clean(string line) =>
        string.Concat(HtmlSign().Replace(line, Decode).Where(c => char.GetUnicodeCategory(c) != UnicodeCategory.Format)).Trim();

    /// <summary>Expects a line that went through <see cref="Clean"/>.</summary>
    public static BridgeParts Split(string line)
    {
        var words = Blank().Split(line.TrimEnd(' ', ',', ';', '.')).Where(word => word.Length > 0).ToList();
        if (words is [var first, ..] && first.Equals("Bridge", StringComparison.OrdinalIgnoreCase)) words.RemoveAt(0);
        var rest = new Queue<string>(WithoutLabel(words));

        var kind = Next(rest, word => !word.Contains(':', StringComparison.Ordinal));
        var address = Next(rest);
        var fingerprint = Next(rest);
        ImmutableArray<string> arguments = [.. rest];

        kind = kind?.ToLowerInvariant() switch
        {
            null => KindOf(arguments),
            "meek" or "meek-azure" => "meek_lite",
            var name => name,
        };

        // lyrebird refuses an obfs4 line without it, and nearly every bridge has 0.
        if (kind == "obfs4" && !arguments.Any(a => a.StartsWith("iat-mode=", StringComparison.Ordinal))) arguments = [.. arguments, "iat-mode=0"];
        return new BridgeParts(kind, address is null ? null : Endpoint.Parse(address), fingerprint, arguments);
    }

    /// <summary>An argument ends the part in front of the arguments, whatever is still missing there.</summary>
    private static string? Next(Queue<string> words, Predicate<string>? fits = null) =>
        words.TryPeek(out var word) && !word.Contains('=', StringComparison.Ordinal) && fits?.Invoke(word) != false ? words.Dequeue() : null;

    /// <summary>Removes a name behind the line, as in "... iat-mode=0 - My bridge".</summary>
    private static IEnumerable<string> WithoutLabel(List<string> words)
    {
        var dash = words.LastIndexOf("-");
        return dash > 0 && !words.Skip(dash).Any(word => word.AsSpan().ContainsAny('=', ':')) ? words.Take(dash) : words;
    }

    /// <summary>For a line that lost its first word. A webtunnel line can have a cert too, so it comes first.</summary>
    private static string KindOf(ImmutableArray<string> arguments)
    {
        var keys = arguments.Select(a => a.Split('=')[0]).ToHashSet();
        if (keys.IsSupersetOf(["url", "ver"])) return "webtunnel";
        if (keys.Contains("cert")) return "obfs4";
        return keys.Overlaps(["ice", "fronts"]) ? "snowflake" : PlainKind;
    }

    private static string Decode(Match sign)
    {
        var (number, hex) = (sign.Groups["number"], sign.Groups["hex"]);
        if (!number.Success && !hex.Success)
        {
            return sign.Groups["name"].Value switch { "amp" => "&", "lt" => "<", "gt" => ">", "quot" => "\"", "nbsp" => " ", _ => sign.Value };
        }

        var code = number.Success
            ? int.Parse(number.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture)
            : int.Parse(hex.ValueSpan, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        return Rune.IsValid(code) ? new Rune(code).ToString() : sign.Value;
    }

    [GeneratedRegex(@"[\s\p{Z}]+")]
    private static partial Regex Blank();

    [GeneratedRegex("&(?:#(?<number>[0-9]{1,7})|#[xX](?<hex>[0-9a-fA-F]{1,6})|(?<name>[a-z]+));")]
    private static partial Regex HtmlSign();
}
