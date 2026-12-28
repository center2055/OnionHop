using Avalonia;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Microsoft.Extensions.Time.Testing;
using OnionHop.App.Apps;
using OnionHop.App.Bridges;
using OnionHop.App.Home;
using OnionHop.App.Logs;
using OnionHop.App.Settings;
using OnionHop.App.Shell;
using OnionHop.App.Start;
using OnionHop.App.Tests.Home;
using OnionHop.App.Tests.Look;
using OnionHop.Core.Log;
using OnionHop.Core.Net;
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
            new AppParts(Data, Connection, () => Cards, SetAutoStart, RepairAutoStart, () => Task.FromResult(HasTray), Ending.RunAsync, () => HasLeft = true, Outside.Parts, _ => Files, window => IsClipboardHeld ? throw new TimeoutException("Timeout opening clipboard.") : window.Clipboard, Book, Detail, Time, Write));
    }

    public UserData Data { get; }

    public FakeConnection Connection { get; } = new();

    public FakeOutside Outside { get; }

    public FakeFiles Files { get; } = new();

    /// <summary>By another program that does not let go. Windows waits a second and gives up.</summary>
    public bool IsClipboardHeld { get; set; }

    public FakeTimeProvider Time { get; } = new(Homes.Noon);

    public List<string> Log { get; } = [];

    /// <summary>The same with the time, cleaned, for the page and the report.</summary>
    public LogBook Book { get; }

    public LogDetail Detail { get; }

    public Ending Ending { get; }

    public RunningApp App { get; }

    public MainWindow Window => App.Window;

    public HomeViewModel Home => Window.Model.Home;

    public BridgesViewModel Bridges => Window.Model.Bridges;

    public SettingsViewModel Settings => Window.Model.Settings;

    public AppsViewModel Apps => Window.Model.Apps;

    /// <summary>The network adapters of this computer.</summary>
    public IReadOnlyList<NetworkCard> Cards { get; set; } = [];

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

    private static Task<UserData> ReadAsync(DirectoryInfo folder) => UserData.OpenAsync(folder.FullName, Systems.Current, new NoProtection(), new ShortTime(), _ => { });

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

    /// <summary>
    /// Files have patience with each other: one save waits for the other, and a file that cannot be read is tried again. Here
    /// each of these pauses is over at once. A clock that stands still would keep two saves at the end from ever being done.
    /// </summary>
    private sealed class ShortTime : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) => base.CreateTimer(callback, state, TimeSpan.Zero, period);
    }

    internal sealed class NoProtection : ISecretProtection
    {
        public string? Protect(string secret) => secret;

        public string? Unprotect(string stored) => stored;
    }
}
