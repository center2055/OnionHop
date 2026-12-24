using System.Text;

namespace FakeTor.Configuration;

internal readonly record struct ConfigLine(string Key, string Value);

/// <summary>Splits a torrc into lines, with the same rules for comments, quotes and long lines as Tor.</summary>
internal static class ConfigText
{
    /// <summary>Null if Tor could not read the text. The reason then went to <paramref name="warn"/>.</summary>
    public static List<ConfigLine>? Read(string text, Action<string> warn)
    {
        var lines = new List<ConfigLine>();
        int at = 0;
        while (SkipToKey(text, ref at))
        {
            int start = at;
            while (at < text.Length && !char.IsWhiteSpace(text[at]) && text[at] != '#')
                at++;
            string key = text[start..at];
            while (at < text.Length && text[at] is ' ' or '\t')
                at++;

            if (at == text.Length || text[at] != '"')
            {
                lines.Add(new(key, PlainValue(text, ref at)));
                continue;
            }
            if (QuotedText.Read(text, ref at) is not { } value)
            {
                warn("Error while parsing configuration: Invalid escape sequence in quoted string");
                return null;
            }
            if (PlainValue(text, ref at).Length > 0)
            {
                warn("Error while parsing configuration: Excess data after quoted string");
                return null;
            }
            lines.Add(new(key, value));
        }
        return lines;
    }

    private static bool SkipToKey(string text, ref int at)
    {
        while (at < text.Length)
        {
            if (text[at] == '#')
                TakeLine(text, ref at);
            else if (char.IsWhiteSpace(text[at]))
                at++;
            else
                return true;
        }
        return false;
    }

    /// <summary>The rest of the line without a comment. A backslash at the end goes on in the next line.</summary>
    private static string PlainValue(string text, ref int at)
    {
        var value = new StringBuilder();
        while (true)
        {
            string line = TakeLine(text, ref at);
            int comment = line.IndexOf('#', StringComparison.Ordinal);
            if (comment >= 0)
                line = line[..comment];
            if (comment >= 0 || !line.EndsWith('\\') || at == text.Length)
                return value.Append(line).ToString().Trim();
            value.Append(line, 0, line.Length - 1);
        }
    }

    private static string TakeLine(string text, ref int at)
    {
        int end = text.IndexOf('\n', at);
        string line = end < 0 ? text[at..] : text[at..end];
        at = end < 0 ? text.Length : end + 1;
        return line;
    }
}
