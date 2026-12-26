using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using OnionHop.Core;
using OnionHop.Core.Log;
using OnionHop.Core.Net;
using OnionHop.Core.Runtime;
using OnionHop.Core.Storage;
using OnionHop.Platform;
using OnionHop.Platform.Start;

namespace OnionHop.App.Start;

/// <summary>The real program: opens the files of the user, starts the window and makes sure that everything is undone at the end.</summary>
internal static class AppStart
{
    /// <summary>After everything is undone. A window that hangs must not keep the program.</summary>
    private static readonly TimeSpan PatienceWithWindow = TimeSpan.FromSeconds(3);

    /// <param name="instance">Hears of later starts.</param>
    /// <param name="isInTray">Starts without the window.</param>
    public static int Run(SingleInstance instance, bool isInTray)
    {
        var time = TimeProvider.System;
        var isPreview = typeof(AppStart).Assembly.GetName().Version!.Major < 4;
        var redactor = new Redactor(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        var lines = new RecentLines(redactor, time);
        var folder = SettingsFolder.Of(isPreview);

        // There is no window yet that this could freeze, and it has to know its language and its place.
        var data = UserData.OpenAsync(folder, Systems.Current, new SecretProtection(), time, lines.Add).GetAwaiter().GetResult();
        var connection = new RealConnection(isPreview, time, lines.Add);
        RunningApp? running = null;
        var ending = new Ending(connection.DisposeAsync, () => running?.SaveAsync() ?? data.DisposeAsync(), time, lines.Add);

        AppDomain.CurrentDomain.UnhandledException += (_, crash) =>
        {
            ending.RunAsync().Wait();
            CrashReport.Save(folder, CrashReport.Of((Exception)crash.ExceptionObject, time.GetUtcNow(), lines.All(), redactor));
        };
        TaskScheduler.UnobservedTaskException += (_, lost) => lines.Add($"Nobody has waited for this: {lost.Exception}");

        using var signals = new StopSignals(ending.RunAsync, () => LeaveFromOutside(Contracts.ExitCodes.Stopped), () => Environment.Exit(Contracts.ExitCodes.Stopped));
        if (!OperatingSystem.IsWindows()) signals.Listen();

        return AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime([], desktop =>
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            desktop.ShutdownRequested += (_, _) => WaitFor(ending.RunAsync());
            desktop.Startup += OnStartup;

            async void OnStartup(object? sender, ControlledApplicationLifetimeStartupEventArgs e)
            {
                var app = Application.Current!;
                var autoStart = AutoStart.OfThisComputer(isPreview);
                running = new RunningApp(app, new AppParts(
                    data,
                    connection,
                    () => LanAddressFinder.ReadCards(),
                    autoStart.SetAsync,
                    autoStart.RepairAsync,
                    () => SystemTray.IsThereAsync(time, CancellationToken.None),
                    ending.RunAsync,
                    () => desktop.Shutdown(Contracts.ExitCodes.Success),
                    time,
                    lines.Add));
                instance.Listen(running.Take, lines.Add);

                // A click on the sign in the dock of macOS, while the window is hidden.
                if (app.TryGetFeature<IActivatableLifetime>() is { } dock) dock.Activated += (_, _) => running.Window.BringToFront();
                await running.OpenAsync(isInTray);
            }
        });
    }

    /// <summary>Not on the thread of the window.</summary>
    private static void LeaveFromOutside(int code)
    {
        Dispatcher.UIThread.Post(() => (Application.Current?.ApplicationLifetime as IControlledApplicationLifetime)?.Shutdown(code));
        Thread.Sleep(PatienceWithWindow);
        Environment.Exit(code);
    }

    /// <summary>The system wants an answer before it goes on. The window keeps moving meanwhile.</summary>
    private static void WaitFor(Task work)
    {
        var frame = new DispatcherFrame();
        work.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
        Dispatcher.UIThread.PushFrame(frame);
    }
}
