using Avalonia.Headless.XUnit;
using Avalonia.Input.Platform;
using OnionHop.App.Logs;
using OnionHop.App.Start;
using OnionHop.App.Tests.Home;
using OnionHop.App.Tests.Look;
using OnionHop.App.Tests.Shell;
using OnionHop.Core.Settings;

namespace OnionHop.App.Tests.Start;

/// <summary>The two switches with which OnionHop forgets something by itself.</summary>
public sealed class PrivacyTests
{
    private const string Address = "an address of the network at home";

    [AvaloniaFact]
    public async Task What_was_copied_goes_after_a_minute()
    {
        await using var bench = await OpenAsync(SettingsRegistry.ClearClipboard);
        await bench.Settings.Files.CopyCommand.ExecuteAsync(Address);

        Pass(bench, CopiedText.Stay - TimeSpan.FromSeconds(1));
        Assert.Equal(Address, await ClipboardAsync(bench));

        Pass(bench, TimeSpan.FromSeconds(1));
        Assert.Null(await ClipboardAsync(bench));
    }

    [AvaloniaFact]
    public async Task What_somebody_has_copied_themselves_stays()
    {
        await using var bench = await OpenAsync(SettingsRegistry.ClearClipboard);
        await bench.Settings.Files.CopyCommand.ExecuteAsync(Address);
        await bench.Window.Clipboard!.SetTextAsync("a letter");

        Pass(bench, CopiedText.Stay);

        Assert.Equal("a letter", await ClipboardAsync(bench));
    }

    [AvaloniaFact]
    public async Task Without_the_switch_everything_that_was_copied_stays()
    {
        await using var bench = await OpenAsync(null);
        await bench.Settings.Files.CopyCommand.ExecuteAsync(Address);

        Pass(bench, CopiedText.Stay);

        Assert.Equal(Address, await ClipboardAsync(bench));
    }

    /// <summary>After the end nobody is there any more who could take it away.</summary>
    [AvaloniaFact]
    public async Task What_was_copied_goes_with_the_program()
    {
        await using var bench = await OpenAsync(SettingsRegistry.ClearClipboard);
        await bench.Settings.Files.CopyCommand.ExecuteAsync(Address);
        var clipboard = bench.Window.Clipboard!;
        bench.Data.Settings.Update(now => now.With(SettingsRegistry.CloseToTray, false));

        bench.Window.Close();
        await bench.Ending.RunAsync();
        bench.Settle();

        Assert.True(bench.HasLeft);
        Assert.Null(await clipboard.TryGetTextAsync());
    }

    /// <summary>After a failure the log is what shows the reason.</summary>
    [AvaloniaFact]
    public async Task The_log_is_forgotten_after_a_disconnect_but_not_after_a_failure()
    {
        await using var bench = await OpenAsync(SettingsRegistry.ClearOnDisconnect);
        var logs = bench.Window.Model.Logs;
        bench.Tell(Homes.Connected());
        bench.Tell(Homes.Failed(Core.Connecting.ReasonCode.PortBusy));
        Assert.False(bench.Book.IsEmpty);

        // Whoever looks at the page has the lines there too, also while it is paused, and the report is made of them.
        bench.Tell(Homes.Connected());
        bench.Time.Advance(LogsViewModel.Heap);
        bench.Settle();
        logs.PauseCommand.Execute(null);
        logs.OpenReport();
        bench.Tell(Snapshots.Disconnecting);
        Assert.Equal((false, false, false), (bench.Book.IsEmpty, logs.Lines.Count == 0, logs.Report is null));
        bench.Tell(Snapshots.Off);
        Assert.Equal((true, true, true), (bench.Book.IsEmpty, logs.Lines.Count == 0, logs.Report is null));
    }

    [AvaloniaFact]
    public async Task Without_the_switch_the_log_stays()
    {
        await using var bench = await OpenAsync(null);

        bench.Tell(Homes.Connected());
        bench.Tell(Snapshots.Off);

        Assert.False(bench.Book.IsEmpty);
    }

    private static async Task<AppBench> OpenAsync(Setting<bool>? switchedOn)
    {
        var bench = await AppBench.OpenAsync(switchedOn is null ? Stage.Settings() : Stage.Settings().With(switchedOn, true));
        bench.Window.Show();
        bench.Settle();
        return bench;
    }

    private static Task<string?> ClipboardAsync(AppBench bench) => bench.Window.Clipboard!.TryGetTextAsync();

    private static void Pass(AppBench bench, TimeSpan time)
    {
        bench.Time.Advance(time);
        Stage.Settle();
    }
}
