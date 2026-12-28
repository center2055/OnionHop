using Avalonia.Headless.XUnit;
using OnionHop.App.Home;
using OnionHop.App.Settings;
using OnionHop.App.Shell;
using OnionHop.App.Tests.Home;
using OnionHop.App.Tests.Look;
using OnionHop.App.Tests.Start;
using OnionHop.Core.Connecting;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;

namespace OnionHop.App.Tests.Settings;

/// <summary>Take over, save, load and delete. Each asks before anything happens.</summary>
public sealed class SettingsFilesTests
{
    private static AppSettings Settings { get; } = Stage.Settings(system: SystemKind.Windows);

    [AvaloniaTheory]
    [InlineData(RowId.ImportAgain)]
    [InlineData(RowId.SaveFile)]
    [InlineData(RowId.DeleteAll)]
    internal async Task Nothing_happens_before_the_answer_and_nothing_after_a_no(RowId row)
    {
        await using var bench = await OpenAsync();

        await OpenRowAsync(bench, row);
        await PressAsync(bench, HomeAction.CloseSheet);

        Assert.Null(Sheet(bench));
        Assert.Empty(bench.Outside.Opened);
        Assert.Null(bench.Files.Written);
        Assert.False(bench.HasLeft);
    }

    [AvaloniaFact]
    public async Task OnionHop_3_can_be_taken_over_again()
    {
        await using var bench = await OpenAsync();
        await OpenRowAsync(bench, RowId.ImportAgain);
        await PressAsync(bench, HomeAction.TakeOverAgain);
        Assert.Contains("nothing of OnionHop 3", Sheet(bench)!.Text, StringComparison.Ordinal);

        bench.Outside.Old = Homes.Report;
        await OpenRowAsync(bench, RowId.ImportAgain);
        await PressAsync(bench, HomeAction.TakeOverAgain);
        Assert.Contains("12", string.Join('\n', Sheet(bench)!.Steps.Select(step => step.Text).Append(Sheet(bench)!.Text)), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task A_file_has_the_settings_and_says_what_it_leaves_out()
    {
        await using var bench = await OpenAsync(Settings
            .With(SettingsRegistry.SocksPort, 9150)
            .With(SettingsRegistry.UpstreamType, UpstreamProxyType.Socks5).With(SettingsRegistry.UpstreamAddress, new ProxyAddress("proxy.example", 1080)).With(SettingsRegistry.UpstreamLogin, new ProxyLogin("jane", "secret")));
        await OpenRowAsync(bench, RowId.SaveFile);
        Assert.Contains("Passwords", Sheet(bench)!.Text, StringComparison.Ordinal);
        Assert.Contains("bridges", Sheet(bench)!.Text, StringComparison.Ordinal);

        await PressAsync(bench, HomeAction.SaveSettings);

        Assert.Equal("onionhop-settings.json", bench.Files.Name);
        Assert.Contains("9150", bench.Files.Written, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", bench.Files.Written, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task A_file_that_cannot_be_written_says_so_and_a_closed_window_says_nothing()
    {
        await using var bench = await OpenAsync();
        await OpenRowAsync(bench, RowId.SaveFile);
        var question = Sheet(bench);

        bench.Files.HasNoPlace = true;
        await PressAsync(bench, HomeAction.SaveSettings);
        Assert.Same(question, Sheet(bench));

        (bench.Files.HasNoPlace, bench.Files.IsBroken) = (false, true);
        await PressAsync(bench, HomeAction.SaveSettings);
        Assert.Equal("The file could not be written.", Sheet(bench)!.Text);
        Assert.DoesNotContain(bench.Log, line => line.Contains("Jane", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task What_reconnects_Tor_says_so_before_the_answer()
    {
        await using var bench = await OpenAsync();
        bench.Tell(Homes.Connected());
        await OpenRowAsync(bench, RowId.ImportAgain);
        Assert.Equal("A change reconnects Tor for a moment.", Sheet(bench)!.After);

        Assert.Equal("This reconnects Tor for a moment.", await AfterAsync(Settings.With(SettingsRegistry.SocksPort, 9150)));
        Assert.Equal("", await AfterAsync(Settings.With(SettingsRegistry.Theme, Core.Settings.Theme.Light)));
        bench.Tell(Snapshot.Off);
        Assert.Equal("", await AfterAsync(Settings.With(SettingsRegistry.SocksPort, 9150)));

        async Task<string> AfterAsync(AppSettings file)
        {
            bench.Settings.Files.CloseSheet();
            bench.Files.Text = SettingsCopy.Write(file, SystemKind.Windows);
            await OpenRowAsync(bench, RowId.LoadFile);
            return Sheet(bench)!.After;
        }
    }

    /// <summary>A file from somebody else can hold anything. So it is shown first, in the words of the page.</summary>
    [AvaloniaFact]
    public async Task What_a_file_changes_is_shown_first_and_can_be_undone()
    {
        await using var bench = await OpenAsync(Settings.With(SettingsRegistry.UpstreamType, UpstreamProxyType.Socks5).With(SettingsRegistry.UpstreamAddress, new ProxyAddress("proxy.example", 1080)).With(SettingsRegistry.UpstreamLogin, new ProxyLogin("jane", "secret")));
        var before = bench.Data.Settings.Current;
        bench.Files.Text = SettingsCopy.Write(Settings.With(SettingsRegistry.Coverage, CoverageMode.Computer).With(SettingsRegistry.ProxyScope, ProxyScope.Local).With(SettingsRegistry.MyCountryDirect, true), SystemKind.Windows);

        await OpenRowAsync(bench, RowId.LoadFile);
        Assert.Empty(Differences(before, bench.Data.Settings.Current));
        Assert.Equal(
            ["Mode: Whole computer", "Websites of your country go direct: On", "System proxy: Off", "Proxy before Tor: None", "Address of the proxy: None", "The login for your proxy is deleted, because the file has another proxy."],
            Sheet(bench)!.Steps.Select(step => step.Text));

        await PressAsync(bench, HomeAction.UseFile);
        Assert.Equal((CoverageMode.Computer, null), (bench.Data.Settings.Current.Get(SettingsRegistry.Coverage), bench.Data.Settings.Current.Get(SettingsRegistry.UpstreamLogin)));
        Assert.Null(Sheet(bench));

        bench.Settings.RestoreOrUndoCommand.Execute(null);
        Assert.Empty(Differences(before, bench.Data.Settings.Current));
    }

    [AvaloniaTheory]
    [InlineData("""{ "KillSwitchEnabled": true }""")]
    [InlineData("no settings at all")]
    [InlineData("")]
    public async Task A_file_without_settings_changes_nothing(string file)
    {
        await using var bench = await OpenAsync();
        bench.Files.Text = file;

        await OpenRowAsync(bench, RowId.LoadFile);

        Assert.Equal([HomeAction.CloseSheet], Sheet(bench)!.Buttons.Select(button => button.Action));
    }

    [AvaloniaFact]
    public async Task A_file_that_cannot_be_read_says_so_and_its_name_is_not_in_the_log()
    {
        await using var bench = await OpenAsync();
        bench.Files.IsBroken = true;

        await OpenRowAsync(bench, RowId.LoadFile);

        Assert.Equal([HomeAction.CloseSheet], Sheet(bench)!.Buttons.Select(button => button.Action));
        Assert.Contains("A file with settings could not be read: IOException", bench.Log);
    }

    [AvaloniaFact]
    public async Task Nothing_changes_while_nobody_chooses_a_file()
    {
        await using var bench = await OpenAsync();

        await OpenRowAsync(bench, RowId.LoadFile);

        Assert.Null(Sheet(bench));
    }

    /// <summary>Whoever presses Enter once too often must not lose everything.</summary>
    [AvaloniaFact]
    public async Task Before_everything_is_deleted_the_harmless_button_has_the_keyboard()
    {
        await using var bench = await OpenAsync();

        await OpenRowAsync(bench, RowId.DeleteAll);

        Assert.Equal([HomeAction.CloseSheet, HomeAction.DeleteStored], Sheet(bench)!.Buttons.Select(button => button.Action));
        Assert.DoesNotContain(Sheet(bench)!.Buttons, button => button.IsNext);
    }

    /// <summary>A last save after it would bring the files back.</summary>
    [AvaloniaFact]
    public async Task Everything_is_deleted_only_after_the_end_and_then_OnionHop_closes()
    {
        await using var bench = await OpenAsync(Settings.With(SettingsRegistry.StartWithComputer, StartWithComputer.Tray));
        await OpenRowAsync(bench, RowId.DeleteAll);
        Task? ended = null;
        bench.Outside.OnDelete = () => ended = bench.Ending.RunAsync();

        await PressAsync(bench, HomeAction.DeleteStored);

        Assert.Equal(["delete everything"], bench.Outside.Opened);
        Assert.True(ended!.IsCompleted);
        Assert.Contains("undo", bench.Connection.Calls);
        Assert.Equal("Off", bench.AutoStart[^1]);
        Assert.True(bench.HasLeft);
    }

    /// <summary>Its connection and its files are gone, so whatever is pressed then can only close it.</summary>
    [AvaloniaTheory]
    [InlineData("the button")]
    [InlineData("the window")]
    [InlineData("another page")]
    public async Task What_could_not_be_deleted_is_named_and_then_OnionHop_only_closes(string how)
    {
        await using var bench = await OpenAsync();
        bench.Outside.Held = ["bridges.json"];
        await OpenRowAsync(bench, RowId.DeleteAll);
        await PressAsync(bench, HomeAction.DeleteStored);
        Assert.Equal(["bridges.json"], Sheet(bench)!.Steps.Select(step => step.Text));
        Assert.False(bench.HasLeft);

        if (how == "the button") await PressAsync(bench, HomeAction.CloseSheet);
        else if (how == "the window") bench.Window.Close();
        else bench.Window.Model.Page = PageKind.Home;
        bench.Settle();

        Assert.True(bench.HasLeft);
    }

    [AvaloniaFact]
    public async Task A_question_is_gone_when_somebody_comes_back_later()
    {
        await using var bench = await OpenAsync();
        await OpenRowAsync(bench, RowId.DeleteAll);

        bench.Window.Model.Page = PageKind.Home;
        bench.Window.Model.Page = PageKind.Settings;

        Assert.Null(Sheet(bench));
    }

    [AvaloniaFact]
    public async Task Own_bridges_have_their_own_page()
    {
        await using var bench = await OpenAsync();

        await OpenRowAsync(bench, RowId.OwnBridges);

        Assert.Equal(PageKind.Bridges, bench.Window.Model.Page);
    }

    private static HomeSheet? Sheet(AppBench bench) => bench.Settings.Files.Sheet;

    /// <summary>A test that fails says which ones, and does not print everything there is.</summary>
    private static IEnumerable<string> Differences(AppSettings a, AppSettings b) => SettingsRegistry.All.Where(setting => a.TextOf(setting) != b.TextOf(setting)).Select(setting => setting.Key);

    private static async Task<AppBench> OpenAsync(AppSettings? settings = null)
    {
        var bench = await AppBench.OpenAsync(settings ?? Settings);
        bench.Window.Show();
        await SettingsPicturesTests.OpenAsync(bench);
        return bench;
    }

    private static async Task OpenRowAsync(AppBench bench, RowId row)
    {
        await ((LinkRowModel)Rows.Get(bench, row)).OpenCommand.ExecuteAsync(null);
        bench.Settle();
    }

    private static async Task PressAsync(AppBench bench, HomeAction action)
    {
        await bench.Settings.Files.DoCommand.ExecuteAsync(Sheet(bench)!.Buttons.First(button => button.Action == action));
        bench.Settle();
    }
}
