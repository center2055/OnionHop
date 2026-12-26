using System.Collections.Immutable;

namespace OnionHop.Core.Bridges;

/// <summary>
/// The texts of the QR codes that bring bridges to a phone. Each is a list as in Tor's own codes, which OnionHop for Android
/// reads, written as JSON. A line has neither quotes nor backslashes, so nothing has to be escaped: Android does not undo that.
/// </summary>
public static class BridgeCode
{
    /// <summary>More makes the squares too small for the camera of a phone. One long line alone may still be longer.</summary>
    private const int MostLines = 3, MostBytes = 600;

    public static ImmutableArray<string> Write(IReadOnlyList<BridgeLine> lines)
    {
        var codes = ImmutableArray.CreateBuilder<string>();
        List<BridgeLine> next = [];
        foreach (var line in lines)
        {
            if (next.Count == MostLines || next.Count > 0 && Text([.. next, line]).Length > MostBytes)
            {
                codes.Add(Text(next));
                next = [];
            }

            next.Add(line);
        }

        if (next.Count > 0) codes.Add(Text(next));
        return codes.ToImmutable();
    }

    /// <summary>All signs are ASCII, so its length is also its size in bytes.</summary>
    private static string Text(IEnumerable<BridgeLine> lines) => $"[{string.Join(',', lines.Select(line => $"\"{line.Raw}\""))}]";
}
