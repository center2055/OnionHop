using System.Collections.Immutable;
using System.Text;

namespace OnionHop.Core.Bridges;

/// <summary>The key=value part of a bridge line.</summary>
internal static class BridgeArguments
{
    /// <summary>Tor hands them over as user name and password of SOCKS5, 255 bytes each. One longer line stops Tor (#93).</summary>
    public const int MostBytes = 2 * 255;

    /// <summary>The size as Tor counts it: joined by ';', with a backslash in front of ';' and '\'.</summary>
    public static int Bytes(IEnumerable<string> arguments) =>
        Encoding.UTF8.GetByteCount(string.Join(';', arguments.Select(Escape)));

    /// <summary>As Tor writes a setting for a bridge program, where ';' separates two of them.</summary>
    public static string Escape(string text) => text.Replace(@"\", @"\\", StringComparison.Ordinal).Replace(";", @"\;", StringComparison.Ordinal);

    public static string? Value(this ImmutableArray<KeyValuePair<string, string>> arguments, string key)
    {
        foreach (var argument in arguments)
        {
            if (argument.Key == key) return argument.Value;
        }

        return null;
    }

    public static bool Has(this ImmutableArray<KeyValuePair<string, string>> arguments, string key) => arguments.Value(key) is not null;
}
