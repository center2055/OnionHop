using Avalonia;
using System;
using System.Threading;
using System.Threading.Tasks;
using OnionHopV3.Core.Services;

namespace OnionHopV3.App;

sealed class Program
{
    /// <summary>
    /// When the app is relaunched as root on macOS, the original user's base directory
    /// is passed via --basedir so the root instance uses the same tor/geoip data.
    /// </summary>
    internal static string? OverrideBaseDirectory { get; private set; }
    internal static Func<string, Task>? IpcMessageHandler { get; set; }
    internal static bool IsIpcCancellationRequested => _singleInstanceIpcCts?.IsCancellationRequested == true;
    private static CancellationTokenSource? _singleInstanceIpcCts;

    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args)
    {
        InstallGlobalExceptionLogging();

        if (OperatingSystem.IsWindows() && (AdminHelperServer.IsHelperMode(args) || AdminHelperServer.IsDaemonMode(args)))
        {
            AdminHelperServer.Run(args);
            return;
        }

        // The uninstaller runs this elevated, so removing OnionHop never leaves Windows Firewall in
        // Tor-only mode with Tor gone (#94).
        if (OperatingSystem.IsWindows() && Array.Exists(args, a => string.Equals(a, "--disable-tor-only-mode", StringComparison.OrdinalIgnoreCase)))
        {
            var (_, message) = OnionHopV3.Core.OnionHopClient.TurnOffTorOnlyModeElevated(line => OnionHopV3.Core.Services.StartupLogger.Write(line));
            OnionHopV3.Core.Services.StartupLogger.Write($"--disable-tor-only-mode: {message}");
            return;
        }

        // The uninstaller runs the first one, elevated, after it has closed OnionHop. The installer runs the
        // second one if it had to end an OnionHop that did not close by itself.
        var uninstall = Array.Exists(args, a => string.Equals(a, "--remove-leftovers", StringComparison.OrdinalIgnoreCase));
        if (OperatingSystem.IsWindows() && (uninstall || Array.Exists(args, a => string.Equals(a, "--repair-after-update", StringComparison.OrdinalIgnoreCase))))
        {
            using var client = new OnionHopV3.Core.OnionHopClient();
            client.Log += (_, line) => OnionHopV3.Core.Services.StartupLogger.Write($"{args[0]}: {line}");
            client.RemoveLeftovers(everything: uninstall);
            return;
        }

        // Parse --basedir argument (used when relaunched as root on macOS).
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--basedir", StringComparison.OrdinalIgnoreCase))
            {
                OverrideBaseDirectory = args[i + 1];
                break;
            }
        }

        var instanceMutex = SingleInstanceIpc.AcquireMutex(out var isPrimary);
        if (!isPrimary)
        {
            var shutdown = Array.Exists(args, a => string.Equals(a, "--shutdown-existing", StringComparison.OrdinalIgnoreCase));

            if (shutdown)
            {
                var (sent, ended) = Tell("shutdown", instanceMutex, seconds: 15);
                ended |= sent && WaitUntilItEnded(instanceMutex, TimeSpan.FromSeconds(30));
                OnionHopV3.Core.Services.StartupLogger.Write($"--shutdown-existing: sent={sent}, ended={ended}");
                instanceMutex.Dispose();
                return;
            }

            (var shown, isPrimary) = Tell("show", instanceMutex, seconds: 10);
            if (shown)
            {
                instanceMutex.Dispose();
                return;
            }

            // IPC failed (e.g., stale/hung primary). Launch this instance as a fallback
            // instead of silently exiting so the app can still open.
            if (!isPrimary)
            {
                instanceMutex.Dispose();
            }
        }

        if (Array.Exists(args, a => string.Equals(a, "--shutdown-existing", StringComparison.OrdinalIgnoreCase)))
        {
            // If we are the primary instance but asked to shutdown, we just exit.
            // This happens if the installer launches us to close us, but we weren't running yet 
            // (or we just acquired the mutex). 
            // If we aren't primary, we sent the message above.
            if (isPrimary)
            {
                instanceMutex.Dispose();
            }
            return;
        }

        if (isPrimary)
        {
            StartSingleInstanceIpcServer();
        }

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            StopSingleInstanceIpcServer();
            if (isPrimary)
            {
                instanceMutex.Dispose();
            }
        }
    }

    // Tries until the message arrives or the running OnionHop has ended: it can be too busy to answer while a
    // tunnel starts, and no longer listens while it closes. A message that is given up on too early leaves it
    // running, or opens a second one.
    private static (bool Sent, bool Ended) Tell(string message, Mutex instanceMutex, int seconds)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        do
        {
            if (SingleInstanceIpc.TrySendAsync(message, timeoutMs: 1000).GetAwaiter().GetResult())
            {
                return (true, false);
            }

            if (WaitUntilItEnded(instanceMutex, TimeSpan.FromMilliseconds(250)))
            {
                return (false, true);
            }
        }
        while (clock.Elapsed < TimeSpan.FromSeconds(seconds));

        return (false, false);
    }

    private static bool WaitUntilItEnded(Mutex instanceMutex, TimeSpan time)
    {
        try
        {
            return instanceMutex.WaitOne(time);
        }
        catch (AbandonedMutexException)
        {
            return true;
        }
    }

    // Last-resort diagnostics: a crash anywhere (including an unguarded async-void UI handler whose
    // exception reaches the synchronization context) is at least recorded to the startup log instead
    // of vanishing. UnobservedTaskException is marked observed so a stray faulted Task can't escalate.
    private static void InstallGlobalExceptionLogging()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            StartupLogger.Write("FATAL unhandled exception.", e.ExceptionObject as Exception);
        };

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            StartupLogger.Write("Unobserved task exception.", e.Exception);
            e.SetObserved();
        };
    }

    private static void StartSingleInstanceIpcServer()
    {
        _singleInstanceIpcCts?.Cancel();
        _singleInstanceIpcCts?.Dispose();
        _singleInstanceIpcCts = new CancellationTokenSource();
        SingleInstanceIpc.StartServer(HandleSingleInstanceMessageAsync, _singleInstanceIpcCts.Token);
    }

    internal static void StopSingleInstanceIpcServer()
    {
        IpcMessageHandler = null;
        try { _singleInstanceIpcCts?.Cancel(); } catch { }
        try { _singleInstanceIpcCts?.Dispose(); } catch { }
        _singleInstanceIpcCts = null;
    }

    private static Task HandleSingleInstanceMessageAsync(string message)
    {
        var handler = IpcMessageHandler;
        if (handler != null)
        {
            return handler(message);
        }

        if (string.Equals(message, "shutdown", StringComparison.OrdinalIgnoreCase))
        {
            Environment.Exit(0);
        }

        return Task.CompletedTask;
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont();

#if DEBUG
        builder = builder.LogToTrace();
#endif

        return builder;
    }
}
