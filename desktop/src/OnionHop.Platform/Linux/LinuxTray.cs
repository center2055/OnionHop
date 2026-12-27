using OnionHop.Platform.Proxy;

namespace OnionHop.Platform.Linux;

/// <summary>
/// Whether this desktop shows signs in a tray. GNOME does so only with an extension, and a window that is hidden without a
/// sign could never be found again.
/// </summary>
internal sealed class LinuxTray(IToolRunner tools)
{
    private const string Watcher = "org.kde.StatusNotifierWatcher";
    private const string Place = "/StatusNotifierWatcher";
    private const string Question = "IsStatusNotifierHostRegistered";

    public async Task<bool> IsThereAsync(CancellationToken cancel)
    {
        try
        {
            var answer = await tools.RunAsync("busctl", ["--user", "get-property", Watcher, Place, Watcher, Question], cancel).ConfigureAwait(false)
                ?? await tools.RunAsync(
                    "gdbus", ["call", "--session", "--dest", Watcher, "--object-path", Place, "--method", "org.freedesktop.DBus.Properties.Get", Watcher, Question], cancel).ConfigureAwait(false);

            // "b true" from the first one, "(<true>,)" from the second.
            return answer is { ExitCode: 0 } && answer.Output.Contains("true", StringComparison.Ordinal);
        }
        catch (IOException)
        {
            return false;
        }
    }
}
