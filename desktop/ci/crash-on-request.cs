// Lets the real app crash: .NET loads this into it because of DOTNET_STARTUP_HOOKS. It throws as soon as the file is there
// that CRASH_WHEN names, or, long before there is a window, when the app needs the part of .NET that CRASH_AT names. What it
// says must not be found in the report.
#:property OutputType=Library

internal static class StartupHook
{
    public static void Initialize()
    {
        if (Environment.GetEnvironmentVariable("CRASH_AT") is { Length: > 0 } part)
        {
            // Whoever needs it waits, so that nothing of the app comes after this.
            AppDomain.CurrentDomain.AssemblyLoad += (_, now) =>
            {
                if (now.LoadedAssembly.GetName().Name == part) Start(Crash).Join();
            };
            return;
        }

        var file = Environment.GetEnvironmentVariable("CRASH_WHEN");
        Start(() =>
        {
            while (!File.Exists(file)) Thread.Sleep(100);
            Crash();
        });
    }

    private static Thread Start(Action work)
    {
        var thread = new Thread(() => work()) { IsBackground = true };
        thread.Start();
        return thread;
    }

    private static void Crash() => throw new InvalidOperationException($"On request, at 203.0.113.9 in {Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)}");
}
