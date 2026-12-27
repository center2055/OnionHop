using Avalonia;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Microsoft.Extensions.Time.Testing;
using OnionHop.App.Home;
using OnionHop.App.Logs;
using OnionHop.App.Shell;
using OnionHop.App.Start;
using OnionHop.App.Tests.Home;
using OnionHop.App.Tests.Look;
using OnionHop.Core.Log;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;
using OnionHop.Core.Storage;

namespace OnionHop.App.Tests.Start;

/// <summary>The whole app in memory, with a connection that connects to nothing and files in a folder of its own.</summary>
internal sealed class AppBench : IAsyncDisposable
{
    private readonly DirectoryInfo _folder;

    private AppBench(DirectoryInfo folder, UserData data, FirstOpening first, string version)
    {
        (_folder, Data, Outside) = (folder, data, new FakeOutside(folder.FullName, first, version));
        (Book, Detail) = (new LogBook(new Redactor("/home/jane"), Time), new LogDetail(Time));
        Ending = new Ending(Connection.DisposeAsync, () => App!.SaveAsync(), Time, Log.Add);
        App = new RunningApp(
            Application.Current!,
            new AppParts(Data, Connection, () => [], SetAutoStart, RepairAutoStart, () => Task.FromResult(HasTray), Ending.RunAsync, () => HasLeft = true, Outside.Parts, Book, Detail, Time, Write));
    }

    public UserData Data { get; }

    public FakeConnection Connection { get; } = new();

    public FakeOutside Outside { get; }

    public FakeTimeProvider Time { get; } = new(Homes.Noon);

    public List<string> Log { get; } = [];

    /// <summary>The same with the time, cleaned, for the page and the report.</summary>
    public LogBook Book { get; }

    public LogDetail Detail { get; }

    public Ending Ending { get; }

    public RunningApp App { get; }

    public MainWindow Window => App.Window;

    public HomeViewModel Home => Window.Model.Home;

    public bool HasTray { get; set; } = true;

    /// <summary>The program would have ended.</summary>
    public bool HasLeft { get; private set; }

    /// <summary>What the system was told about the start with the computer.</summary>
    public List<string> AutoStart { get; } = [];

    /// <param name="settings">Null: those of a new user.</param>
    /// <param name="place">Where the window was the last time.</param>
    /// <param name="heldFile">Cannot be read while the app starts.</param>
    /// <param name="first">Null: OnionHop 4 has run here before.</param>
    /// <param name="version">Of the app that runs.</param>
    public static async Task<AppBench> OpenAsync(AppSettings? settings = null, WindowPlace? place = null, string? heldFile = null, FirstOpening? first = null, string version = "v4.0.0")
    {
        var folder = Directory.CreateTempSubdirectory("onionhop-app-");
        using var held = heldFile is null ? null : new FileStream(Path.Combine(folder.FullName, heldFile), FileMode.Create, FileAccess.Write, FileShare.None);
        var data = await ReadAsync(folder);
        data.Settings.Update(_ => settings ?? Stage.Settings());
        if (place is not null) data.Remember(place);
        return new AppBench(folder, data, first ?? new FirstOpening(IsNew: false, Taken: null), version);
    }

    /// <summary>What the next start would find.</summary>
    public async Task<WindowPlace?> ReadPlaceAsync()
    {
        await using var data = await ReadAsync(_folder);
        return data.WindowPlace();
    }

    /// <summary>Whether the next start would ask the first questions.</summary>
    public async Task<bool> WillAskAgainAsync()
    {
        await Data.SavedAsync();
        await using var data = await ReadAsync(_folder);
        return FirstOpening.Of(data, taken: null).IsNew;
    }

    /// <summary>Shows a state of the connection at once.</summary>
    public void Tell(Core.Connecting.Snapshot snapshot)
    {
        Connection.Tell(snapshot);
        Settle();
    }

    /// <summary>Also lets the pause between two states pass.</summary>
    public void Settle()
    {
        Time.Advance(SnapshotSource.Pause);
        Stage.Settle();
    }

    public WriteableBitmap Picture()
    {
        Settle();
        return Window.CaptureRenderedFrame()!;
    }

    public async ValueTask DisposeAsync()
    {
        // Two files that are saved at once wait for each other, and only the test makes the time go on.
        var ending = Ending.RunAsync();
        while (await Task.WhenAny(ending, Task.Delay(20)) != ending) Time.Advance(TimeSpan.FromMilliseconds(100));
        App.Dispose();
        _folder.Delete(recursive: true);
    }

    private static async Task<UserData> ReadAsync(DirectoryInfo folder)
    {
        // It has patience with a file that it cannot read.
        var time = new FakeTimeProvider();
        var opening = UserData.OpenAsync(folder.FullName, Systems.Current, new NoProtection(), time, _ => { });
        while (!opening.IsCompleted) time.Advance(TimeSpan.FromMilliseconds(100));
        return await opening;
    }

    private void Write(string line)
    {
        Log.Add(line);
        Book.Add(line);
    }

    private Task SetAutoStart(StartWithComputer choice)
    {
        AutoStart.Add($"{choice}");
        return Task.CompletedTask;
    }

    private Task RepairAutoStart(StartWithComputer choice)
    {
        AutoStart.Add($"repair {choice}");
        return Task.CompletedTask;
    }

    private sealed class NoProtection : ISecretProtection
    {
        public string? Protect(string secret) => secret;

        public string? Unprotect(string stored) => stored;
    }
}
