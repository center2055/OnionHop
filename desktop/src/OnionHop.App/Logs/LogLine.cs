using System.Globalization;
using System.Text.RegularExpressions;

namespace OnionHop.App.Logs;

internal enum LogLevel
{
    Normal,
    Warning,
    Error,
}

/// <summary>One line of the log. Always English, so that everybody who helps can read it.</summary>
/// <param name="Number">Goes up by one with every line.</param>
/// <param name="At">With the clock of this computer.</param>
/// <param name="Source">The program that says it.</param>
/// <param name="Level">How bad it is.</param>
/// <param name="Message">What happened.</param>
internal sealed partial record LogLine(long Number, DateTimeOffset At, string Source, LogLevel Level, string Message)
{
    private const string Us = "OnionHop";
    private const string WarningWord = "Warning: ", ErrorWord = "Error: ";

    /// <summary>What Core writes in front of the lines of the other programs.</summary>
    private static readonly IReadOnlyList<(string Start, string Source)> Others = [("Tor: ", "Tor"), ("ArtiHop: ", "ArtiHop"), ("Bridge program: ", "lyrebird"), ("Tunnel program: ", "sing-box")];

    /// <summary>For the page, where the day is seldom of interest.</summary>
    public string Clock => At.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    /// <summary>Stands in front of the message.</summary>
    public string LevelWord => Level switch
    {
        LogLevel.Warning => WarningWord,
        LogLevel.Error => ErrorWord,
        _ => "",
    };

    public static LogLine Of(long number, DateTimeOffset at, string text)
    {
        var (start, source) = Others.FirstOrDefault(other => text.StartsWith(other.Start, StringComparison.Ordinal), (Start: "", Source: Us));
        text = text[start.Length..];
        if (source == Us) return OfUs(number, at, text);
        var head = Head().Match(text);
        var level = head.Groups["level"].Value switch
        {
            "warn" or "WARN" => LogLevel.Warning,
            "err" or "ERROR" or "FATAL" => LogLevel.Error,

            // The bridge program is only heard when it complains.
            "" when source == "lyrebird" => LogLevel.Warning,
            _ => LogLevel.Normal,
        };
        return new LogLine(number, at, source, level, text[head.Length..]);
    }

    /// <summary>
    /// For the file and the report. The clock and the calendar are the same on every computer: in 3.8.3 a Persian one wrote
    /// dates that nobody else could read.
    /// </summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{At.UtcDateTime:yyyy-MM-dd HH:mm:ss} {Source}: {LevelWord}{Message}");

    private static LogLine OfUs(long number, DateTimeOffset at, string text) => text switch
    {
        _ when text.StartsWith(WarningWord, StringComparison.Ordinal) => new LogLine(number, at, Us, LogLevel.Warning, text[WarningWord.Length..]),
        _ when text.StartsWith(ErrorWord, StringComparison.Ordinal) => new LogLine(number, at, Us, LogLevel.Error, text[ErrorWord.Length..]),
        _ => new LogLine(number, at, Us, Surprise().IsMatch(text) ? LogLevel.Error : Trouble().IsMatch(text) ? LogLevel.Warning : LogLevel.Normal, text),
    };

    /// <summary>
    /// Tor and sing-box write their own time, which is that of our line, and the level. As long as sing-box has not read its
    /// settings it counts the seconds instead. ArtiHop writes the level and the part of the program.
    /// </summary>
    [GeneratedRegex(@"^(?:[+-]\d{4} [\d-]+ [\d:]+ (?<level>[A-Z]+)|(?<level>[A-Z]+)\[\d+\]) |^(?:[A-Z][a-z]{2} \d\d [\d:.]+ )?\[(?<level>debug|info|notice|warn|err)\] |^\s*(?<level>TRACE|DEBUG|INFO|WARN|ERROR) (?:[\w:]+: )?")]
    private static partial Regex Head();

    /// <summary>What must never happen.</summary>
    [GeneratedRegex("^(?:Unexpected|Nobody has waited|A listener failed)")]
    private static partial Regex Surprise();

    /// <summary>The words that our own lines use when something goes on without what was wanted.</summary>
    [GeneratedRegex(@"\b(?:could not|cannot|failed|damaged|too long|not reached|no answer|goes on without|runs without|worse than|in use|did not|does not count|There is no|ended with|Not undone|check of the tunnel)\b")]
    private static partial Regex Trouble();
}
