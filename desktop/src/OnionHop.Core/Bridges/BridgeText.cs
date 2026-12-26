using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OnionHop.Core.Bridges;

/// <summary>
/// Reads whatever people paste: lists, chat messages, numbered lines, web pages, JSON and the content of a QR code. The
/// beginning of a line may be repaired, never its end: a cut address would look like a good one.
/// </summary>
public static partial class BridgeText
{
    /// <summary>What programs put around a text to mark it. An opening one needs a closing one.</summary>
    private const string Marks = "\"'`*\u201c\u201d\u201e\u2018\u2019\u00ab\u00bb";

    /// <summary>One result for each line with a bridge or something else, without blank lines and comments.</summary>
    public static ImmutableArray<BridgeCheck> Read(string pasted)
    {
        var lines = Split(pasted);
        return [.. lines.Select((line, index) => Check(lines.ElementAtOrDefault(index - 1)?.Text ?? "", line, lines.ElementAtOrDefault(index + 1)?.Text ?? ""))];
    }

    /// <summary>The pieces that <see cref="Read"/> looks at, in the same order. Those of a list share the number of its line.</summary>
    internal static ImmutableArray<TextLine> Split(string pasted) =>
    [
        .. from line in TextsOfJson(pasted) ?? Breaks().Split(pasted).Select((text, index) => new TextLine(index + 1, text))
           from piece in Breaks().Split(OtherTag().Replace(TagBetweenLines().Replace(line.Text, "\n"), ""))
           from entry in EntriesOfList(Trimmed(piece)) ?? [piece]
           let text = Trimmed(entry)
           where text.Length > 0 && text[0] != '#'
           select new TextLine(line.Number, text),
    ];

    /// <summary>
    /// An e-mail can break a line behind its name or in front of its arguments. What is left then looks like a plain bridge,
    /// but is none.
    /// </summary>
    private static BridgeCheck Check(string before, TextLine line, string after)
    {
        var check = BridgeValidator.Check(line.Text, line.Number);
        if (check is BridgeCheck.Invalid && WithoutChat(line.Text) is { } bare) check = BridgeValidator.Check(bare, line.Number);

        var isTorn = check is BridgeCheck.Valid { Line.Transport: Transport.Plain } && (NameAlone().IsMatch(before) || ArgumentAtStart().IsMatch(after));
        return isTorn ? new BridgeCheck.Invalid(line.Number, BridgeProblem.Argument, Transport.Plain) : check;
    }

    /// <summary>
    /// The bridge in a line that begins with something else: a sender, a number, a sign of a list, quotes. Null if there is
    /// none, or more than one, because then nobody can tell where the first one ends.
    /// </summary>
    private static string? WithoutChat(string line)
    {
        if (BridgeStart().Matches(line) is not [var start]) return null;

        // Without the name of a kind, a word in front can say what this address really is.
        var front = line[..start.Index];
        if (!start.Groups["kind"].Success && WordBridge().Replace(front, "").Any(char.IsLetter)) return null;

        var bridge = line[start.Index..];
        if (front.Length == 0 || !Marks.Contains(front[^1], StringComparison.Ordinal)) return bridge;

        bridge = bridge.TrimEnd(' ', ',', ';');
        return Marks.Contains(bridge[^1], StringComparison.Ordinal) ? bridge.TrimEnd([.. Marks]) : null;
    }

    /// <summary>
    /// The texts in JSON: all that stand in a list, and of the named ones those with a bridge. Null if it is something else.
    /// </summary>
    private static List<TextLine>? TextsOfJson(string pasted)
    {
        var json = Trimmed(pasted);
        if (json is not (['[', .., ']'] or ['{', .., '}'])) return null;

        var bytes = Encoding.UTF8.GetBytes(json);
        var line = pasted.AsSpan(0, pasted.IndexOf(json[0], StringComparison.Ordinal)).Count('\n') + 1;
        var counted = 0;
        var reader = new Utf8JsonReader(bytes);
        var texts = new List<TextLine>();
        var isNamed = false;
        try
        {
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.String && reader.GetString() is { } text && (!isNamed || BridgeStart().IsMatch(text)))
                {
                    var start = (int)reader.TokenStartIndex;
                    line += bytes.AsSpan(counted..start).Count((byte)'\n');
                    counted = start;
                    texts.Add(new TextLine(line, text));
                }

                isNamed = reader.TokenType == JsonTokenType.PropertyName;
            }
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException) // The second one is for half a sign.
        {
            return null;
        }

        return texts.Count > 0 ? texts : null;
    }

    /// <summary>
    /// The lines in ['obfs4 ...', 'obfs4 ...'], the content of Tor's QR codes. Null if the text is something else or damaged:
    /// then nobody can tell where a line was meant to end.
    /// </summary>
    private static IEnumerable<string>? EntriesOfList(string text) =>
        QuotedList().Match(text) is { Success: true } list ? list.Groups["entry"].Captures.Select(entry => entry.Value) : null;

    private static string Trimmed(string text)
    {
        var (start, end) = (0, text.Length);
        while (start < end && IsBlank(text[start])) start++;
        while (end > start && IsBlank(text[end - 1])) end--;
        return text[start..end];

        static bool IsBlank(char c) => char.IsWhiteSpace(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format;
    }

    /// <summary>Everything that ends a line in some program.</summary>
    [GeneratedRegex(@"\r\n|[\n-\r\u0085\u2028\u2029]")]
    private static partial Regex Breaks();

    [GeneratedRegex(@"</?(?:br|p|div|li|ul|ol|table|tr|td|pre|h[1-6])(?:\s[^<>]*)?/?>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TagBetweenLines();

    [GeneratedRegex(@"</?[A-Za-z][A-Za-z0-9]*(?:\s[^<>]*)?/?>")]
    private static partial Regex OtherTag();

    [GeneratedRegex("""^\[ *(?:'(?<entry>[^']+)'|"(?<entry>[^"]+)") *(?:, *(?:'(?<entry>[^']+)'|"(?<entry>[^"]+)") *)*\]\z""")]
    private static partial Regex QuotedList();

    /// <summary>A name begins a bridge also right behind a sign or a word of another script. An address could be a part of something longer.</summary>
    [GeneratedRegex(@"(?:(?<![A-Za-z0-9_])(?<kind>(?:obfs4|webtunnel|snowflake|meek(?:_lite|-azure)?|dnstt|conjure|vanilla)\s+)|(?<![\p{L}\p{Nd}_:=,/.-]))(?:[0-9]{1,3}(?:\.[0-9]{1,3}){3}|\[[0-9a-f:.]+\]):[0-9]{1,5}(?=\s)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BridgeStart();

    [GeneratedRegex(@"\bbridges?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WordBridge();

    /// <summary>With room for a number and for the signs of a quoted e-mail.</summary>
    [GeneratedRegex(@"^[^a-z]*(?:bridge[^a-z]+)?(?:obfs4|webtunnel|snowflake|meek_lite|dnstt)[^a-z0-9]*\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NameAlone();

    [GeneratedRegex("^[^A-Za-z0-9]*[A-Za-z0-9_-]+=")]
    private static partial Regex ArgumentAtStart();
}

/// <summary>One piece of a pasted text and the number of the line it stands in, counted from 1.</summary>
internal sealed record TextLine(int Number, string Text);
