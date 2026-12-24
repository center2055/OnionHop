using System.Globalization;
using System.Text;

namespace FakeTor.Configuration;

/// <summary>Quoted values as Tor reads and writes them, in the configuration and on the control port.</summary>
internal static class QuotedText
{
    /// <summary>Reads the quoted value that begins at <paramref name="at"/> and moves behind it. Null if it is broken.</summary>
    public static string? Read(string text, ref int at) => ReadBytes(text, ref at) is { } bytes ? Encoding.UTF8.GetString(bytes) : null;

    /// <summary>The same for a secret. An escape such as \303 is one byte, and only several of them together may be a letter.</summary>
    public static byte[]? ReadBytes(string text, ref int at)
    {
        var value = new List<byte>();
        at++;
        while (at < text.Length && text[at] != '\n')
        {
            if (text[at] == '"')
            {
                at++;
                return [.. value];
            }
            if (text[at] == '\\')
            {
                if (Escape(text, ref at) is not { } b)
                    return null;
                value.Add(b);
                continue;
            }
            int length = text.AsSpan(at).IndexOfAny('"', '\\', '\n');
            string plain = length < 0 ? text[at..] : text.Substring(at, length);
            value.AddRange(Encoding.UTF8.GetBytes(plain));
            at += plain.Length;
        }
        return null;
    }

    public static string Write(string value)
    {
        var text = new StringBuilder("\"");
        foreach (byte b in Encoding.UTF8.GetBytes(value))
            text.Append(b switch
            {
                (byte)'"' => "\\\"",
                (byte)'\\' => @"\\",
                (byte)'\n' => @"\n",
                (byte)'\r' => @"\r",
                (byte)'\t' => @"\t",
                < 32 or > 126 => "\\" + Convert.ToString(b, 8).PadLeft(3, '0'),
                _ => ((char)b).ToString(),
            });
        return text.Append('"').ToString();
    }

    /// <summary>Reads the escape at the backslash and moves behind it. Null if Tor does not know it.</summary>
    private static byte? Escape(string text, ref int at)
    {
        at++;
        char c = at < text.Length ? text[at] : '\0';
        if (c == 'x' && at + 2 < text.Length && byte.TryParse(text.AsSpan(at + 1, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out byte hex))
        {
            at += 3;
            return hex;
        }
        if (c is >= '0' and <= '7')
        {
            int digits = 1;
            while (digits < 3 && at + digits < text.Length && text[at + digits] is >= '0' and <= '7')
                digits++;
            int octal = Convert.ToInt32(text.Substring(at, digits), 8);
            at += digits;
            return octal <= 255 ? (byte)octal : null;
        }
        at++;
        return c switch
        {
            'n' => (byte)'\n',
            'r' => (byte)'\r',
            't' => (byte)'\t',
            '"' or '\\' or '\'' => (byte)c,
            _ => null,
        };
    }
}
