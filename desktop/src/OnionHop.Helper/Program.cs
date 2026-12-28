using OnionHop.Helper.Linux;
using OnionHop.Helper.Windows;
using OnionHop.Tunnel;

namespace OnionHop.Helper;

internal static class Program
{
    private const int Good = 0;
    private const int Failed = 1;
    private const int WrongStart = 2;

    /// <summary>Only the app starts the helper, and only for as long as it lives itself.</summary>
    public static async Task<int> Main(string[] arguments)
    {
        try
        {
            if (OperatingSystem.IsLinux() && SignedStart.IsMeant(arguments)) SignedStart.Become(arguments);
            if (OperatingSystem.IsLinux() && LinuxWatcher.IsMeant(arguments)) await LinuxWatcher.RunAsync().ConfigureAwait(false);
            else if (HelperStart.Parse(arguments) is not { } start) return WrongStart;
            else if (OperatingSystem.IsWindows()) await WindowsHelper.RunAsync(start).ConfigureAwait(false);
            else if (OperatingSystem.IsLinux()) await LinuxHelper.RunAsync(start).ConfigureAwait(false);
            else return WrongStart;
            return Good;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or HelperException)
        {
            // There is no app to talk to. It sees the number, and on Linux also this line.
            await Console.Error.WriteLineAsync(error.Message).ConfigureAwait(false);
            return Failed;
        }
    }
}
