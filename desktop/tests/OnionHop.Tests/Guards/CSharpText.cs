using System.Text.RegularExpressions;

namespace OnionHop.Tests.Guards;

/// <summary>
/// Tells code, texts and comments of a C# file apart, so that a guard finds a word only where it means something.
/// Both results are as long as the file and have the same line breaks, everything else is blank. Comments are in neither.
/// </summary>
internal sealed partial class CSharpText
{
    private readonly string _source;
    private readonly char[] _code;
    private readonly char[] _strings;
    private int _at;

    private CSharpText(string source)
    {
        _source = source;
        _code = Blank(source);
        _strings = Blank(source);
        ReadCode(insideText: false);
    }

    public string Code => new(_code);

    /// <summary>The texts with their quotes.</summary>
    public string Strings => new(_strings);

    public static CSharpText Read(string source) => new(source);

    /// <summary>The line number of a place in the file, as an editor counts.</summary>
    public static int LineAt(string text, int index) => text.AsSpan(0, index).Count('\n') + 1;

    private static char[] Blank(string source) => [.. source.Select(c => c is '\n' or '\r' ? c : ' ')];

    private void ReadCode(bool insideText)
    {
        var depth = 0;
        while (_at < _source.Length)
        {
            if (Match(Comment()) is { } comment)
            {
                _at += comment.Length;
            }
            else if (Match(TextStart()) is { } start)
            {
                ReadText(start);
            }
            else if (Match(Character()) is { } character)
            {
                _at += character.Length;
            }
            else
            {
                if (insideText && depth == 0 && _source[_at] == '}')
                {
                    return;
                }

                depth += _source[_at] switch { '{' => 1, '}' => -1, _ => 0 };
                _code[_at] = _source[_at];
                _at++;
            }
        }
    }

    private void ReadText(Match start)
    {
        var quotes = start.Groups["quotes"].Value;
        var isVerbatim = start.Value.Contains('@');
        var isRaw = quotes.Length >= 3;
        var dollars = start.Value.Count(c => c == '$');
        Keep(start.Length);

        while (_at < _source.Length)
        {
            var braces = RunOf('{');
            if (dollars > 0 && braces >= dollars && (isRaw || braces % 2 == 1))
            {
                _at += braces;
                ReadCode(insideText: true);
                _at += dollars;
            }
            else if (!isRaw && braces > 0)
            {
                Keep(braces);
            }
            else if (!isRaw && !isVerbatim && _source[_at] == '\\')
            {
                Keep(2);
            }
            else if (isVerbatim && !isRaw && RunOf('"') >= 2)
            {
                Keep(2);
            }
            else if (RunOf('"') >= quotes.Length)
            {
                Keep(quotes.Length);
                return;
            }
            else if (!isRaw && !isVerbatim && _source[_at] == '\n')
            {
                // A single quote in a #region or #error line. It must not turn the rest of the file round.
                return;
            }
            else
            {
                Keep(1);
            }
        }
    }

    private void Keep(int count)
    {
        for (var end = Math.Min(_at + count, _source.Length); _at < end; _at++)
        {
            _strings[_at] = _source[_at];
        }
    }

    private int RunOf(char c) => _source.AsSpan(_at).IndexOfAnyExcept(c) is >= 0 and var length ? length : _source.Length - _at;

    private Match? Match(Regex regex) => regex.Match(_source, _at) is { Success: true } match ? match : null;

    [GeneratedRegex(@"\G(//[^\r\n]*|/\*.*?\*/)", RegexOptions.Singleline)]
    private static partial Regex Comment();

    // Quotes after "@" are never those of a raw text: @"""a""" is a verbatim text with quotes in it.
    [GeneratedRegex(@"\G(\$?@\$?(?<quotes>"")|\$*(?<quotes>""{3,}|""))")]
    private static partial Regex TextStart();

    [GeneratedRegex(@"\G'(\\.[^'\r\n]*|[^\\'])'")]
    private static partial Regex Character();
}
