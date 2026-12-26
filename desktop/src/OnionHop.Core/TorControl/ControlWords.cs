using System.Collections.Immutable;

namespace OnionHop.Core.TorControl;

/// <summary>
/// The text of an event taken apart, such as NOTICE BOOTSTRAP PROGRESS=50 SUMMARY="Loading relays". Tor puts words with a
/// name behind the plain ones and may add new ones at any time.
/// </summary>
internal sealed record ControlWords(ImmutableArray<string> Plain, ImmutableDictionary<string, string> Named)
{
    public static ControlWords Read(string text)
    {
        var plain = ImmutableArray.CreateBuilder<string>();
        var named = ImmutableDictionary.CreateBuilder<string, string>();
        var at = 0;
        while (true)
        {
            while (at < text.Length && text[at] == ' ') at++;
            if (at == text.Length) return new ControlWords(plain.ToImmutable(), named.ToImmutable());

            var start = at;
            while (at < text.Length && text[at] is not (' ' or '=')) at++;
            if (at < text.Length && text[at] == '=')
            {
                var name = text[start..at++];
                named[name] = ReadValue(text, ref at);
            }
            else
            {
                plain.Add(text[start..at]);
            }
        }
    }

    public string? this[string name] => Named.GetValueOrDefault(name);

    private static string ReadValue(string text, ref int at)
    {
        var start = at;
        if (at < text.Length && text[at] == '"' && QuotedText.TryRead(text, ref at, out var quoted)) return quoted;
        at = start;
        while (at < text.Length && text[at] != ' ') at++;
        return text[start..at];
    }
}
