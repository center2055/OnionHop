using OnionHop.Core.Connecting;

namespace OnionHop.App.Start;

/// <summary>
/// What somebody can send who asks for help: the version, the system, where the connection stands and the last lines of the
/// log. No bridge, no address and no relay, because people post it in public.
/// </summary>
internal static class StateReport
{
    /// <param name="now">The connection.</param>
    /// <param name="when">Written with Western digits and calendar on every computer (3.8.3).</param>
    /// <param name="recent">The last lines of the log, cleaned already.</param>
    public static string Of(Snapshot now, DateTimeOffset when, IEnumerable<string> recent) => string.Join('\n', [
        .. CrashReport.Head(when),
        "",
        now.State is ConnectionState.Failed { Report: var report } ? $"Failed: {report.Main.Code} at {report.BrokeAt}" : now.State.GetType().Name,
        .. now.Attempts.Select(attempt => $"{attempt.Way.Transport}: {attempt.Result} at {attempt.Percent}% {attempt.Reason?.Code}".TrimEnd()),
        "",
        .. recent,
        ""]);
}
