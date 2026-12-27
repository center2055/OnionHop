using OnionHop.App.Logs;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;

namespace OnionHop.App.Start;

/// <summary>
/// What somebody can send who asks for help: the version, the system, what was asked for, where the connection stands and
/// the last lines of the log. No bridge, no address and no relay, because people post it in public (#81, #98).
/// </summary>
internal static class StateReport
{
    /// <param name="now">The connection.</param>
    /// <param name="asked">What the settings ask for, in the words of <see cref="Diary"/>.</param>
    /// <param name="settings">Of the changed ones only the names are told.</param>
    /// <param name="when">Written with Western digits and calendar on every computer (3.8.3).</param>
    /// <param name="book">Its last lines are in it.</param>
    public static string Of(Snapshot now, string asked, AppSettings settings, DateTimeOffset when, LogBook book) => book.Redactor.Clean(string.Join('\n', [
        .. CrashReport.Head(when),
        "",
        asked,
        $"Changed settings: {string.Join(", ", SettingsRegistry.All.Where(settings.IsChanged).Select(setting => setting.Key).DefaultIfEmpty("none"))}",
        "",
        now.State is ConnectionState.Failed { Report: var report } ? $"Failed: {report.Main.Code} at {report.BrokeAt}" : now.State.GetType().Name,
        .. now.Attempts.Select(attempt => $"{Diary.NameOf(attempt.Way.Transport)}: {attempt.Result} at {attempt.Percent}%{(attempt.Reason is { } why ? $", {why.Code}" : "")}"),
        "",
        .. book.Last(),
        ""]));
}
