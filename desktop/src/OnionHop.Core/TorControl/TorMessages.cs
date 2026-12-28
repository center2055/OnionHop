using System.Globalization;
using System.Text.RegularExpressions;
using OnionHop.Core.Connecting;
using OnionHop.Core.Engines;
using OnionHop.Core.Log;

namespace OnionHop.Core.TorControl;

/// <summary>What Tor's own words mean for the connection. The words were read in the source of Tor 0.4.9.</summary>
internal static partial class TorMessages
{
    /// <summary>In brackets behind it stands what the bridge program does not like about the proxy of the user.</summary>
    private const string RefusedTheProxy = "failed to configure the pluggable transport's outgoing proxy";

    /// <summary>The first that fits counts, so what is exact stands before what is general.</summary>
    private static readonly IReadOnlyList<(string Words, ReasonCode Code)> Known =
    [
        ("Address already in use", ReasonCode.PortBusy),
        ("Cannot assign requested address", ReasonCode.ShareAddressGone),
        ("Failed to bind one of the listener ports", ReasonCode.PortBusy),
        (RefusedTheProxy, ReasonCode.UpstreamProxyFailed),
        ("failed at launch", ReasonCode.TransportDidNotStart),
        ("failed the configuration protocol", ReasonCode.TransportDidNotStart),
        ("terminated with status code", ReasonCode.TransportDidNotStart),
        ("managed proxy encountered a method error", ReasonCode.TransportDidNotStart),
        ("ur clock is", ReasonCode.ClockWrong),
        ("Proxy failed to parse or resolve", ReasonCode.UpstreamProxyFailed),
        ("another Tor process is running with the same data directory", ReasonCode.EngineStopped),
        ("Failed to parse/validate config", ReasonCode.ConfigRefused),
        ("Reading config failed", ReasonCode.ConfigRefused),
    ];

    /// <summary>
    /// Said about the next step of the way. Without bridges that is the proxy of the user. With bridges it is lyrebird, a
    /// proxy for Tor too, and then a single bridge did not answer. That happens all the time and is no reason (#44).
    /// </summary>
    private static readonly IReadOnlyList<string> AboutTheProxy =
    [
        "Proxy Client: unable to connect",
        "Make sure that the proxy server is up and running",
        "proxy sent back an unexpected status code",
        "supports none of our available authentication methods",
    ];

    /// <summary>
    /// N/A is a bridge program that Tor itself has ended, after a complaint that is in the log already, or because the
    /// network was switched off (measured).
    /// </summary>
    private const string EndedByTor = "Managed proxy \"N/A\"";

    /// <summary>
    /// After these Tor stays at 0 percent without another word. A program that breaks down later is started again by Tor.
    /// </summary>
    private static readonly IReadOnlyList<string> BridgeProgramIsGone =
        [RefusedTheProxy, "failed at launch", "failed the configuration protocol"];

    /// <summary>A line that Tor only writes when more is wanted than usual, see <see cref="LogDetail"/>.</summary>
    public static bool IsDetail(string line) => DetailLine().IsMatch(line);

    /// <summary>
    /// Said about every bridge, again and again, or at every start about files that we gave Tor ourselves. It helps nobody
    /// and hides the lines that do.
    /// </summary>
    public static bool SaysNothing(string line) => EmptyLine().IsMatch(line);

    /// <summary>
    /// A program has asked for an address and not for a name, so it may have looked up the name past Tor. Every connection out
    /// of the tunnel looks like that to Tor, although the name was asked through it.
    /// </summary>
    public static bool WarnsOfAddress(string line) => line.Contains("is giving Tor only an IP address", StringComparison.Ordinal);

    public static bool SaysThatBridgeProgramIsGone(string line) => BridgeProgramIsGone.Any(words => line.Contains(words, StringComparison.Ordinal));

    /// <summary>What a line of the log complains about. Null: nothing that would end a connection.</summary>
    public static ReasonCode? ProblemIn(string line, bool withBridges)
    {
        if (line.Contains(EndedByTor, StringComparison.Ordinal)) return null;
        foreach (var (words, code) in Known)
        {
            if (line.Contains(words, StringComparison.Ordinal)) return code;
        }

        return !withBridges && AboutTheProxy.Any(words => line.Contains(words, StringComparison.Ordinal)) ? ReasonCode.UpstreamProxyFailed : null;
    }

    /// <summary>
    /// A report about the start, null if it is another event. The percentage says more than most complaints, so only those
    /// that name a cause are kept. In 3.x, 1 to 4 percent meant that the bridge program had failed. That was wrong: at 2
    /// percent it runs, and no bridge answers. If it is really missing, Tor says so.
    /// </summary>
    public static BootstrapProgress? Bootstrap(ControlWords words)
    {
        if (!words.Plain.Contains("BOOTSTRAP") || !int.TryParse(words["PROGRESS"], NumberStyles.None, CultureInfo.InvariantCulture, out var percent)) return null;
        ReasonCode? problem = words["REASON"] switch
        {
            "PT_MISSING" => ReasonCode.TransportDidNotStart,
            "CLOCK_SKEW" => ReasonCode.ClockWrong,
            _ => null,
        };
        return new BootstrapProgress(percent, problem is { } code ? new Reason(code, words["WARNING"]) : null);
    }

    /// <summary>
    /// Why Tor has ended, by its last words. The first complaint counts: "Address already in use" is followed by "Reading
    /// config failed". The lines are cleaned already and belong to this start alone.
    /// </summary>
    public static Reason WhyEnded(IEnumerable<string> lastLines, int exitCode)
    {
        var complaints = lastLines.Where(line => line.Contains("[err]", StringComparison.Ordinal) || line.Contains("[warn]", StringComparison.Ordinal)).ToList();
        foreach (var line in complaints)
        {
            // A wrong clock slows Tor down but never ends it.
            if (ProblemIn(line, withBridges: true) is { } code and not ReasonCode.ClockWrong) return new Reason(code, line);
        }

        var last = complaints.Count > 0 ? $". {complaints[^1]}" : "";
        return new Reason(ReasonCode.EngineStopped, string.Create(CultureInfo.InvariantCulture, $"It ended with code {exitCode}{last}"));
    }

    /// <summary>In front of it stands only the time.</summary>
    [GeneratedRegex(@"^(?:[A-Z][a-z]{2} \d\d [\d:.]+ )?\[(?:info|debug)\] ")]
    private static partial Regex DetailLine();

    [GeneratedRegex(@"\[notice\] (?:Bridge '.*' has both an IPv4 and an IPv6 address\.|new bridge descriptor ')|\[warn\] Path for \w+ \(.*\) is relative and will resolve to ")]
    private static partial Regex EmptyLine();
}
