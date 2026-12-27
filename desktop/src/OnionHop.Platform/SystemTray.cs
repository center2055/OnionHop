using OnionHop.Platform.Linux;
using OnionHop.Platform.Proxy;

namespace OnionHop.Platform;

public static class SystemTray
{
    /// <summary>Whether people can see the sign of OnionHop in a tray right now. Windows and macOS always have one.</summary>
    public static Task<bool> IsThereAsync(TimeProvider time, CancellationToken cancel) =>
        OperatingSystem.IsLinux() ? new LinuxTray(new ToolRunner(time)).IsThereAsync(cancel) : Task.FromResult(true);
}
