// Lets the real app crash while it is connected: .NET loads this into it because of DOTNET_STARTUP_HOOKS, and it throws as
// soon as the file is there that CRASH_WHEN names. What it says must not be found in the report.
#:property OutputType=Library

internal static class StartupHook
{
    public static void Initialize()
    {
        var file = Environment.GetEnvironmentVariable("CRASH_WHEN");
        new Thread(() =>
        {
            while (!File.Exists(file)) Thread.Sleep(100);
            throw new InvalidOperationException($"On request, at 203.0.113.9 in {Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)}");
        }) { IsBackground = true }.Start();
    }
}
