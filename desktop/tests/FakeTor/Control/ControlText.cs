using System.Text;
using FakeTor.Configuration;

namespace FakeTor.Control;

/// <summary>Builds and reads the lines of the control port.</summary>
internal static class ControlText
{
    public const string Ok = "250 OK\r\n";

    /// <summary>The last or only line of a reply.</summary>
    public static string End(int code, string text) => $"{code} {text}\r\n";

    /// <summary>A line of a reply that goes on.</summary>
    public static string Middle(int code, string text) => $"{code}-{text}\r\n";

    /// <summary>One value of GETINFO: on its own line, or as a data block if it has more than one line.</summary>
    public static string Value(string key, string value)
    {
        if (!value.Contains('\n', StringComparison.Ordinal))
            return Middle(250, $"{key}={value}");
        var block = new StringBuilder($"250+{key}=\r\n");
        foreach (string line in value.TrimEnd('\n').Split('\n'))
            block.Append(line.StartsWith('.') ? "." : "").Append(line).Append("\r\n");
        return block.Append(".\r\n").ToString();
    }

    /// <summary>A reply with one line for each text.</summary>
    public static string Lines(int code, IReadOnlyList<string> texts) =>
        string.Concat(texts.Take(texts.Count - 1).Select(text => Middle(code, text))) + End(code, texts[^1]);

    public static string ConfChanged(IEnumerable<string> names, TorOptions options)
    {
        var lines = names.SelectMany(name => options.All(name) is { Count: > 0 } values ? values.Select(value => $"650-{name}={value}\r\n") : [$"650-{name}\r\n"]);
        return $"650-CONF_CHANGED\r\n{string.Concat(lines)}650 OK\r\n";
    }

    /// <summary>Reads "Key=Value Key="a b" Key". A key without a value gets an empty one. Null if a quote is broken.</summary>
    public static List<ConfigLine>? Pairs(string text)
    {
        var pairs = new List<ConfigLine>();
        int at = 0;
        while (true)
        {
            while (at < text.Length && text[at] == ' ')
                at++;
            if (at == text.Length)
                return pairs;
            string key = TakeUntil(text, ref at, "= ");
            string? value = "";
            if (at < text.Length && text[at] == '=')
            {
                at++;
                value = at < text.Length && text[at] == '"' ? QuotedText.Read(text, ref at) : TakeUntil(text, ref at, " ");
            }
            if (value is null || key.Length == 0)
                return null;
            pairs.Add(new(key, value));
        }
    }

    private static string TakeUntil(string text, ref int at, string ends)
    {
        int length = text.AsSpan(at).IndexOfAny(ends);
        string part = length < 0 ? text[at..] : text.Substring(at, length);
        at += part.Length;
        return part;
    }
}
