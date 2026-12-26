using System.Globalization;
using System.Text.RegularExpressions;
using OnionHop.Core.Connecting;

namespace OnionHop.Core.Engines;

/// <summary>What the lines of ArtiHop mean.</summary>
internal static partial class ArtiHopMessages
{
    public const string ControlPortIsOpen = "control listener ready addr=127.0.0.1:";

    private static readonly IReadOnlyList<(string Words, ReasonCode Code)> Known =
    [
        ("failed to bind", ReasonCode.PortBusy),
        ("failed to parse bridges config", ReasonCode.ConfigRefused),
        ("failed to build Tor client config", ReasonCode.ConfigRefused),
        ("Clock is skewed", ReasonCode.ClockWrong),
        ("possibly due to clock skew", ReasonCode.ClockWrong),
        ("We seem to be offline", ReasonCode.NoNetwork),
    ];

    /// <summary>How far it is, counted as Tor does. Null if the line does not say.</summary>
    public static int? Percent(string line)
    {
        // Only now apps can connect. "Tor client bootstrapped" comes a moment before.
        if (line.Contains("SOCKS5 listener ready", StringComparison.Ordinal)) return 100;
        return Progress().Match(line) is { Success: true } match ? AsTorCounts(int.Parse(match.Groups[1].ValueSpan, CultureInfo.InvariantCulture)) : null;
    }

    public static ReasonCode? ProblemIn(string line)
    {
        foreach (var (words, code) in Known)
        {
            if (line.Contains(words, StringComparison.Ordinal)) return code;
        }

        return null;
    }

    public static Reason WhyEnded(IReadOnlyList<string> lastLines, int exitCode)
    {
        // The shell that starts it on Linux and macOS ends so when it could not, and its last line says why.
        if (exitCode is 126 or 127 && lastLines is [.., var refusal]) return new Reason(ReasonCode.EngineMissing, refusal);

        var complaints = lastLines.Where(line => line.Contains("Error", StringComparison.Ordinal) || line.Contains("ERROR", StringComparison.Ordinal)).ToList();
        foreach (var line in complaints)
        {
            if (ProblemIn(line) is { } code) return new Reason(code, line);
        }

        return new Reason(ReasonCode.EngineStopped, string.Create(CultureInfo.InvariantCulture, $"It ended with code {exitCode}{(complaints.Count > 0 ? $". {complaints[^1]}" : "")}"));
    }

    /// <summary>
    /// ArtiHop counts the connection up to 15 and the lists after that: first that of the network, from 45 on that of the
    /// relays. Left as it is, a try that gets stuck would give the wrong reason (#89).
    /// </summary>
    internal static int AsTorCounts(int percent) => percent switch
    {
        <= 0 => 5,
        < 15 => 10,
        15 => 15,
        < 45 => 25 + (percent - 16) * 19 / 28,
        < 100 => 45 + (percent - 45) * 29 / 54,
        _ => 95,
    };

    [GeneratedRegex(@"bootstrap progress: (?:Stuck at )?(\d{1,3})%")]
    private static partial Regex Progress();
}
