using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using OnionHop.App.Settings;
using OnionHop.Core;
using OnionHop.Core.Computer;
using OnionHop.Core.Import;
using OnionHop.Core.Log;
using OnionHop.Core.Net;
using OnionHop.Core.Runtime;
using OnionHop.Core.Storage;
using OnionHop.Platform;
using OnionHop.Platform.Linux;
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
        var folder = SettingsFolder.Of(isPreview);
        var watch = new CrashWatch(folder, new Redactor(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)), time);
        var lines = watch.Lines;
        AppDomain.CurrentDomain.UnhandledException += (_, crash) => watch.Take((Exception)crash.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, lost) => lines.Add($"Nobody has waited for this: {lost.Exception}");

        // There is no window yet that this could freeze, and it has to know its language and its place.
        var data = UserData.OpenAsync(folder, Systems.Current, new SecretProtection(), time, lines.Add).GetAwaiter().GetResult();

        var apps = new InstalledApps([AppContext.BaseDirectory, ProgramsFolder.Of(isPreview)]);
        var import = new V3Import(SettingsFolder.Of(preview: false), Systems.Current, new SecretProtection(), lines.Add);
        var taken = import.AtFirstStartAsync(data, ListFilesAsync).GetAwaiter().GetResult();
        using var detail = new LogDetail(time);
        var connection = new RealConnection(isPreview, data, time, lines.Add, detail);
        RunningApp? running = null;
        var ending = new Ending(connection.DisposeAsync, () => running?.SaveAsync() ?? data.DisposeAsync(), time, lines.Add);
        watch.Ending = ending;

        using var signals = new StopSignals(ending.RunAsync, () => LeaveFromOutside(Contracts.ExitCodes.Stopped), () => Environment.Exit(Contracts.ExitCodes.Stopped));
        if (!OperatingSystem.IsWindows()) signals.Listen();

        // At every end but a kill, also when somebody presses Ctrl+C twice.
        AppDomain.CurrentDomain.ProcessExit += (_, _) => RunAsRoot.GiveBack(folder);

        async Task<ImmutableArray<string>> ListFilesAsync() => AppChoices.FilesOf(await apps.ListAsync(CancellationToken.None).ConfigureAwait(false));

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
                    ToOutside(folder, time, FirstOpening.Of(data, taken), () => import.AgainAsync(data, ListFilesAsync), apps),
                    window => new WindowFiles(window),
                    window => window.Clipboard,
                    lines,
                    detail,
                    time,
                    lines.Add));
                instance.Listen(running.Take, lines.Add);

                // A click on the sign in the dock of macOS, while the window is hidden.
                if (app.TryGetFeature<IActivatableLifetime>() is { } dock) dock.Activated += (_, _) => running.Window.BringToFront();
                await running.OpenAsync(isInTray);
            }
        });
    }

    private static Outside ToOutside(string folder, TimeProvider time, FirstOpening first, Func<Task<ImportReport?>> importAgain, IInstalledApps apps)
    {
        // The engines run there for previews too, see RealConnection.
        var programs = ProgramsFolder.Of(typeof(AppStart).Assembly.GetName().Version!.Major < 4);
        return new Outside(
            Systems.Current,
            new RouteClient(time).AskAsync,
            website => SystemPages.Open(website),
            page => SystemPages.Open(page),

            // Nothing finds an OnionHop 3 that is open yet, so nothing asks for this either.
            () => Task.CompletedTask,

            // Only Linux can have nobody who asks for the password.
            $"sudo \"{AutoStart.ProgramPath}\"",
            AppContext.BaseDirectory,
            programs,
            Path.Combine(programs, Contracts.Folders.Transports, OperatingSystem.IsWindows() ? "lyrebird.exe" : "lyrebird"),
            folder,
            $"{Contracts.Releases.TagPrefix}{typeof(AppStart).Assembly.GetName().Version!.ToString(3)}",
            first,
            new SettingsOutside(importAgain, () => StoredFiles.Delete(folder, programs)),
            apps);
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
