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
        if (HelperStart.Parse(arguments) is not { } start || !OperatingSystem.IsWindows()) return WrongStart;
        try
        {
            await WindowsHelper.RunAsync(start).ConfigureAwait(false);
            return Good;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Nobody listens any more. The app sees the number.
            return Failed;
        }
    }
}
