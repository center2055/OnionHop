using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace OnionHop.Core.TorControl;

/// <summary>
/// Quoted text as Tor reads and writes it, in its configuration and on the control port. What we write is pure ASCII:
/// Tor for Windows reads bytes in the old code page of the system, but an escaped byte is the same everywhere.
/// </summary>
internal static class QuotedText
{
    public static string Write(string value)
    {
        var text = new StringBuilder("\"");
        foreach (var b in Encoding.UTF8.GetBytes(value))
        {
            if (b is (byte)'"' or (byte)'\\') text.Append('\\').Append((char)b);
            else if (b is >= 32 and <= 126) text.Append((char)b);
            else text.Append('\\').Append(Convert.ToString(b, 8).PadLeft(3, '0'));
        }

        return text.Append('"').ToString();
    }

    /// <summary>Reads the quoted text that begins at a place and moves behind it. False: it does not end.</summary>
    public static bool TryRead(string text, ref int at, [NotNullWhen(true)] out string? value)
    {
        var bytes = new List<byte>();
        value = null;
        for (at++; at < text.Length && text[at] != '"'; at++)
        {
            if (text[at] != '\\')
            {
                bytes.AddRange(Encoding.UTF8.GetBytes(text, at, 1));
                continue;
            }

            if (++at == text.Length) return false;
            bytes.Add(ReadEscaped(text, ref at));
        }

        if (at >= text.Length) return false;
        at++;
        value = Encoding.UTF8.GetString([.. bytes]);
        return true;
    }

    /// <summary>One byte, such as n, " or 303. Stops at its last sign.</summary>
    private static byte ReadEscaped(string text, ref int at)
    {
        if (text[at] is not (>= '0' and <= '7'))
        {
            return text[at] switch { 'n' => (byte)'\n', 'r' => (byte)'\r', 't' => (byte)'\t', var other => (byte)other };
        }

        var number = text[at] - '0';
        while (at + 1 < text.Length && text[at + 1] is >= '0' and <= '7' && number < 32) number = number * 8 + text[++at] - '0';
        return (byte)number;
    }
}
