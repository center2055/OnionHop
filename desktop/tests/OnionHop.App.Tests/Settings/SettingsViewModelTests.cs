using System.Collections.Immutable;
using System.Net;
using System.Net.NetworkInformation;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.VisualTree;
using OnionHop.App.Controls;
using OnionHop.App.Home;
using OnionHop.App.Settings;
using OnionHop.App.Shell;
using OnionHop.App.Tests.Home;
using OnionHop.App.Tests.Look;
using OnionHop.App.Tests.Shell;
using OnionHop.App.Tests.Start;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Net;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;

namespace OnionHop.App.Tests.Settings;

/// <summary>What the page Settings does, in the whole app.</summary>
public sealed class SettingsViewModelTests
{
    private static readonly NetworkCard Ethernet = Card("Ethernet", "192.168.1.7");

    [AvaloniaFact]
    public async Task A_change_counts_at_once_and_can_be_seen()
    {
        await using var bench = await OpenAsync();
        var row = Rows.Get(bench, RowId.CloseToTray);
        Assert.False(row.CanTurn);

        Stage.Click(bench.Window, Rows.Control<Switch>(bench, RowId.CloseToTray));

        Assert.False(bench.Data.Settings.Current.Get(SettingsRegistry.CloseToTray));
        Assert.True(row.IsChanged);
        Assert.Equal("Back to: On", row.Ui.BackTo);
    }

    [AvaloniaFact]
    public async Task One_row_can_be_set_back_and_that_can_be_undone()
    {
        await using var bench = await OpenAsync(Settings.With(SettingsRegistry.SocksPort, 9150).With(SettingsRegistry.HttpPort, 9180), SettingsTab.Network);
        var back = Rows.Control<Button>(bench, RowId.SocksPort);
        back.Focus();

        Press(bench, PhysicalKey.Enter);
        Assert.Equal((9050, 9180), Ports(bench));
        Assert.Equal("9050", Rows.Control<EntryBox>(bench, RowId.SocksPort).Text);

        // The keyboard is still there, and the sign is a word now.
        Assert.True(back.IsFocused);
        Press(bench, PhysicalKey.Enter);
        Assert.Equal((9150, 9180), Ports(bench));

        static (int, int) Ports(AppBench bench) => (bench.Data.Settings.Current.Get(SettingsRegistry.SocksPort), bench.Data.Settings.Current.Get(SettingsRegistry.HttpPort));
    }

    /// <summary>Otherwise "Undo" would also take back what somebody has chosen after it.</summary>
    [AvaloniaFact]
    public async Task After_another_change_nothing_can_be_undone_any_more()
    {
        await using var bench = await OpenAsync(Settings.With(SettingsRegistry.SocksPort, 9150), SettingsTab.Network);
        var row = Rows.Get(bench, RowId.SocksPort);
        row.TurnCommand.Execute(null);
        Assert.True(row.CanUndo);

        ((SwitchRow)Rows.Get(bench, RowId.AmpCache)).IsOn = true;

        Assert.False(row.CanUndo);
        Assert.False(row.CanTurn);
    }

    /// <summary>Whoever has set everything back must not lose the bridges or the language, and can change their mind.</summary>
    [AvaloniaFact]
    public async Task Everything_can_be_set_back_and_that_can_be_undone()
    {
        var before = Settings
            .With(SettingsRegistry.SocksPort, 9150).With(SettingsRegistry.Theme, Core.Settings.Theme.Light).With(SettingsRegistry.UpstreamLogin, new ProxyLogin("jane", "secret"))
            .With(SettingsRegistry.Language, "de").With(SettingsRegistry.Apps, Homes.Apps);
        await using var bench = await OpenAsync(before);
        bench.Data.Bridges.Update(own => own.Add([new OwnBridge("a bridge of the user")]));

        bench.Settings.RestoreOrUndoCommand.Execute(null);

        var now = bench.Data.Settings.Current;
        Assert.Equal((9050, null, "de"), (now.Get(SettingsRegistry.SocksPort), now.Get(SettingsRegistry.UpstreamLogin), now.Get(SettingsRegistry.Language)));
        Assert.Equal(Homes.Apps, now.Get(SettingsRegistry.Apps));
        Assert.Single(bench.Data.Bridges.Current.All);
        Assert.Equal("Die Standards sind wieder da.", bench.Settings.DoneText);

        bench.Settings.RestoreOrUndoCommand.Execute(null);
        Assert.Empty(Differences(before, bench.Data.Settings.Current));
        Assert.Null(bench.Settings.DoneText);
    }

    /// <summary>A single row says it. The button that changes all of them at once did it without a word.</summary>
    [AvaloniaFact]
    public async Task Before_everything_is_set_back_the_page_says_what_that_does_to_the_connection()
    {
        const string stays = "Your language, your own bridges, apps and websites stay.";
        const string direct = " “Bridges” and “Proxy before Tor” go back too, so OnionHop can contact Tor directly.";
        await using var bench = await OpenAsync(Settings.With(SettingsRegistry.Theme, Core.Settings.Theme.Light));
        bench.Tell(Homes.Connected());
        Assert.Equal(stays, Hint());

        bench.Data.Settings.Update(now => now.With(SettingsRegistry.Bridges, BridgeUse.Always));
        bench.Settle();
        Assert.Equal($"{stays}{direct} This reconnects Tor for a moment.", Hint());

        bench.Tell(Snapshot.Off);
        Assert.Equal(stays + direct, Hint());

        string? Hint() => bench.Window.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Name == "RestoreHint").Text;
    }

    [AvaloniaFact]
    public async Task A_wrong_value_stays_in_its_field_with_the_reason_and_is_not_saved()
    {
        await using var bench = await OpenAsync(part: SettingsTab.Network);

        var field = Rows.Type(bench, RowId.SocksPort, "99999");

        Assert.Equal(("99999", "A whole number from 1024 to 65535."), (field.Text, Rows.Get(bench, RowId.SocksPort).Ui.Problem));
        Assert.Equal(9050, bench.Data.Settings.Current.Get(SettingsRegistry.SocksPort));

        // Something else on the page changes, and it is still there to be put right.
        ((SwitchRow)Rows.Get(bench, RowId.AmpCache)).IsOn = true;
        bench.Settle();
        Assert.Equal(("99999", true), (field.Text, Rows.Get(bench, RowId.SocksPort).Ui.Problem is not null));

        Rows.Type(bench, RowId.SocksPort, "9150");
        Assert.Equal(("9150", null), (field.Text, Rows.Get(bench, RowId.SocksPort).Ui.Problem));
        Assert.Equal(9150, bench.Data.Settings.Current.Get(SettingsRegistry.SocksPort));
    }

    [AvaloniaFact]
    public async Task A_wrong_value_goes_when_the_setting_is_changed_somewhere_else()
    {
        await using var bench = await OpenAsync(part: SettingsTab.Network);
        var field = Rows.Type(bench, RowId.SocksPort, "99999");

        bench.Data.Settings.Update(now => now.With(SettingsRegistry.SocksPort, 9150));
        bench.Settle();

        Assert.Equal(("9150", null), (field.Text, Rows.Get(bench, RowId.SocksPort).Ui.Problem));
    }

    [AvaloniaFact]
    public async Task A_wrong_value_goes_when_everything_is_set_back()
    {
        await using var bench = await OpenAsync(part: SettingsTab.Network);
        var field = Rows.Type(bench, RowId.SocksPort, "99999");

        bench.Settings.RestoreOrUndoCommand.Execute(null);
        bench.Settle();

        Assert.Equal(("9050", null), (field.Text, Rows.Get(bench, RowId.SocksPort).Ui.Problem));
    }

    /// <summary>#28: the port was taken and nothing said so. Only Tor needs its port. The other one moves away by itself.</summary>
    [AvaloniaFact]
    public async Task A_port_that_is_taken_says_so_until_there_is_another_one()
    {
        await using var bench = await OpenAsync(part: SettingsTab.Network);
        var row = Rows.Get(bench, RowId.SocksPort);

        bench.Tell(Homes.Failed(ReasonCode.PortBusy));
        Assert.Equal("Another program uses this port. Close it or type another port.", row.Ui.Problem);

        // Nobody has tried the new one yet, whatever else happens meanwhile.
        Rows.Type(bench, RowId.SocksPort, "9150");
        bench.Tell(Homes.Failed(ReasonCode.PortBusy, Snapshots.Try()));
        Assert.Null(row.Ui.Problem);

        Rows.Type(bench, RowId.SocksPort, "9050");
        Assert.NotNull(row.Ui.Problem);
        bench.Tell(Homes.Connected() with { Ports = new LocalPorts(9050, 9081, []) });
        Assert.Null(row.Ui.Problem);
        Assert.StartsWith("Another program uses this port. Right now it is 9081.", Rows.Get(bench, RowId.HttpPort).Ui.Hint, StringComparison.Ordinal);
    }

    /// <summary>#81 and #98: a password in a log or a report that somebody puts into a public place.</summary>
    [AvaloniaFact]
    public async Task The_password_of_the_proxy_is_seen_nowhere()
    {
        const string password = "correct horse";
        await using var bench = await OpenAsync(Settings.With(SettingsRegistry.UpstreamType, UpstreamProxyType.Socks5).With(SettingsRegistry.UpstreamAddress, new ProxyAddress("proxy.example", 1080)), SettingsTab.Network);

        var field = Rows.Control<EntryBox>(bench, RowId.UpstreamPassword);
        Rows.Type(bench, RowId.UpstreamPassword, password);
        Assert.Equal("Type the user name first.", Rows.Get(bench, RowId.UpstreamPassword).Ui.Problem);
        Assert.Equal('*', field.PasswordChar);

        Rows.Type(bench, RowId.UpstreamUser, "jane");
        Rows.Type(bench, RowId.UpstreamPassword, password);
        Assert.Equal(new ProxyLogin("jane", password), bench.Data.Settings.Current.Get(SettingsRegistry.UpstreamLogin));

        // It is saved, so nothing has to show it again, not even how long it is.
        Assert.Equal(("", "Saved"), (field.Text, field.PlaceholderText));
        await bench.Settings.Files.OpenAsync(RowId.SaveFile);
        await bench.Settings.Files.DoCommand.ExecuteAsync(bench.Settings.Files.Sheet!.Buttons[0]);
        var everything = string.Join('\n', bench.Log.Append(bench.Files.Written!).Concat(Rows.Of(bench).Select(row => $"{row.Ui}")).Concat(bench.Outside.Opened));
        Assert.Contains("proxy.example", everything, StringComparison.Ordinal);
        Assert.DoesNotContain(password, everything, StringComparison.Ordinal);
        Assert.DoesNotContain("jane", bench.Files.Written, StringComparison.Ordinal);
    }

    /// <summary>#85: which address to type into the phone. In 3.x nobody could find out.</summary>
    [AvaloniaFact]
    public async Task Sharing_shows_what_to_type_into_the_other_device()
    {
        await using var bench = await OpenAsync(Settings.With(SettingsRegistry.ShareLan, true));
        var row = Rows.Get(bench, RowId.Addresses);
        Assert.False(row.IsShown);
        Assert.Contains("The addresses for them are shown here", Rows.Get(bench, RowId.ShareLan).Ui.Hint, StringComparison.Ordinal);

        bench.Tell(Homes.Connected() with { Ports = new LocalPorts(9050, 9080, [new IPEndPoint(IPAddress.Parse("192.0.2.7"), 9050)]) });

        Assert.True(row.IsShown);
        Assert.Equal(["192.0.2.7:9050", "192.0.2.7:9080"], row.Ui.Addresses.Select(line => line.Text));
        await ((AddressesRow)row).CopyCommand.ExecuteAsync(row.Ui.Addresses[0].Text);
        Assert.Equal("192.0.2.7:9050", await bench.Window.Clipboard!.TryGetTextAsync());
    }

    /// <summary>The router can hand out another address tomorrow, so the adapter is what is saved.</summary>
    [AvaloniaFact]
    public async Task Sharing_on_one_address_remembers_the_adapter_and_says_when_it_is_gone()
    {
        await using var bench = await OpenAsync(Settings.With(SettingsRegistry.ShareLan, true), SettingsTab.Network, Ethernet, Card("Wi-Fi", "192.168.1.8"));
        var row = (ListRow)Rows.Get(bench, RowId.ShareInterface);
        Assert.Equal(["All", "192.168.1.7", "192.168.1.8"], row.Ui.Choices.Select(choice => choice.Text));

        row.Chosen = row.Ui.Choices[2].Value;
        Assert.Equal("Wi-Fi", bench.Data.Settings.Current.Get(SettingsRegistry.ShareInterface));
        Assert.Null(row.Ui.Problem);

        bench.Cards = [Ethernet];
        bench.Window.Model.Page = PageKind.Home;
        await SettingsPicturesTests.OpenAsync(bench);
        Assert.Equal("This address is not there right now. OnionHop does not connect without it.", row.Ui.Problem);
        Assert.Equal("Wi-Fi", row.Chosen);
    }

    /// <summary>#57: the list was filled again and the choice in it was gone, or jumped to the first line and was saved.</summary>
    [AvaloniaFact]
    public async Task A_list_that_is_filled_again_keeps_its_choice()
    {
        await using var bench = await OpenAsync(Settings.With(SettingsRegistry.ExitCountry, "AT"), SettingsTab.Network);
        var box = Rows.Control<ChoiceBox>(bench, RowId.ExitCountry);
        Assert.Equal("Austria", ((Choice)box.SelectedItem!).Text);

        bench.Data.Settings.Update(now => now.With(SettingsRegistry.Language, "de"));
        bench.Settle();

        Assert.Equal("Österreich", ((Choice)box.SelectedItem!).Text);

        // What a list says that has no lines for a moment.
        ((ListRow)Rows.Get(bench, RowId.ExitCountry)).Chosen = null;
        Assert.Equal("AT", bench.Data.Settings.Current.Get(SettingsRegistry.ExitCountry));
    }

    /// <summary>Whoever looks through the countries would lose their place.</summary>
    [AvaloniaFact]
    public async Task A_list_is_not_filled_again_when_something_else_changes()
    {
        await using var bench = await OpenAsync(part: SettingsTab.Advanced);
        var box = Rows.Control<ChoiceBox>(bench, RowId.EntryCountry);
        var filled = 0;
        box.PropertyChanged += (_, change) => filled += change.Property == ItemsControl.ItemsSourceProperty ? 1 : 0;

        bench.Tell(Homes.Connected());
        bench.Settle();

        Assert.EndsWith("A change reconnects Tor for a moment.", Rows.Get(bench, RowId.EntryCountry).Ui.Hint, StringComparison.Ordinal);
        Assert.Equal(0, filled);

        bench.Data.Settings.Update(now => now.With(SettingsRegistry.Language, "de"));
        bench.Settle();
        Assert.Equal(1, filled);
    }

    /// <summary>#45: Snowflake was blocked, and the way through the AMP cache could not be found.</summary>
    [AvaloniaFact]
    public async Task The_way_through_the_AMP_cache_can_be_switched_on()
    {
        await using var bench = await OpenAsync(part: SettingsTab.Network);

        Stage.Click(bench.Window, InView(bench, Rows.Control<Switch>(bench, RowId.AmpCache)));

        Assert.True(bench.Data.Settings.Current.Get(SettingsRegistry.AmpCache));
        Assert.Contains("AMP", Rows.Get(bench, RowId.Fronts).Ui.Hint, StringComparison.Ordinal);
    }

    /// <summary>Whoever reads the page while nothing runs does not need to know what would happen to a connection.</summary>
    [AvaloniaFact]
    public async Task Only_a_connection_can_be_interrupted()
    {
        const string sentence = "A change reconnects Tor for a moment.";
        await using var bench = await OpenAsync(part: SettingsTab.Network);
        Assert.DoesNotContain(Rows.Of(bench), row => row.Ui.Hint?.Contains(sentence, StringComparison.Ordinal) == true);

        bench.Tell(Homes.Connected());

        Assert.Equal(sentence, Rows.Get(bench, RowId.SocksPort).Ui.Hint);
        Assert.Null(Rows.Get(bench, RowId.HttpPort).Ui.Hint);
    }

    /// <summary>#80: a mode that needs the rights of an administrator asked for them without a word before it.</summary>
    [AvaloniaFact]
    public async Task What_needs_admin_rights_says_so_before_it_is_chosen()
    {
        await using var bench = await OpenAsync(part: SettingsTab.Network);

        var hints = Rows.Get(bench, RowId.Coverage).Ui.Choices.Select(choice => choice.Hint!.Contains("No admin rights", StringComparison.Ordinal) ? "none" : choice.Hint.Contains("admin rights", StringComparison.Ordinal) ? "admin" : choice.Hint);

        Assert.Equal(["none", "admin", "admin"], hints);
        foreach (var mode in new[] { CoverageMode.Apps, CoverageMode.Computer })
        {
            bench.Data.Settings.Update(now => now.With(SettingsRegistry.Coverage, mode));
            bench.Settle();
            Assert.Contains("Needs admin rights.", Rows.Get(bench, RowId.Coverage).Ui.Hint, StringComparison.Ordinal);
        }
    }

    [AvaloniaFact]
    public async Task A_search_shows_hits_of_all_parts_and_the_part_is_there_again_after_it()
    {
        await using var bench = await OpenAsync(part: SettingsTab.Advanced);

        bench.Settings.Search = "port";
        Assert.Null(bench.Settings.MarkedTab);
        Assert.Contains(RowId.SocksPort, Shown(bench));
        Assert.False(bench.Settings.CanRestore);

        bench.Settings.Search = "";
        Assert.Equal(SettingsTab.Advanced, bench.Settings.MarkedTab);
        Assert.All(Shown(bench), row => Assert.Equal(SettingsTab.Advanced, SettingsTable.TabOf(SettingsTable.Rows.First(known => known.Id == row).Group)));

        bench.Settings.Search = "qqqq";
        Assert.True(bench.Settings.HasNoHit);
        Assert.Empty(Shown(bench));
    }

    /// <summary>A part that is pressed while a search runs ends the search, also the part that was open before it.</summary>
    [AvaloniaFact]
    public async Task A_press_on_a_part_ends_the_search()
    {
        await using var bench = await OpenAsync();
        bench.Settings.Search = "kill";
        bench.Settle();
        var parts = bench.Window.GetVisualDescendants().OfType<Tabs>().Single();

        Stage.Click(bench.Window, (Control)parts.ContainerFromIndex(0)!);

        Assert.Equal(("", SettingsTab.General), (bench.Settings.Search, bench.Settings.MarkedTab));
    }

    [AvaloniaTheory]
    [InlineData(HomeAction.ChangePort, RowId.SocksPort)]
    [InlineData(HomeAction.ChangeSharing, RowId.ShareInterface)]
    [InlineData(HomeAction.CheckProxy, RowId.UpstreamType)]
    [InlineData(HomeAction.OpenTorOnly, RowId.TorOnly)]
    internal async Task Home_leads_to_the_row_that_it_means(HomeAction action, RowId row)
    {
        await using var bench = await AppBench.OpenAsync(Settings.With(SettingsRegistry.ShareLan, true).With(SettingsRegistry.UpstreamType, UpstreamProxyType.Socks5).With(SettingsRegistry.UpstreamAddress, new ProxyAddress("proxy.example", 1080)));
        bench.Window.Show();
        bench.Settle();

        bench.Home.DoCommand.Execute(new HomeButton(action, "", IsNext: true));
        await bench.Settings.LookingAround;
        bench.Settle();

        Assert.Equal(PageKind.Settings, bench.Window.Model.Page);
        var focused = (Control)bench.Window.FocusManager!.GetFocusedElement()!;
        Assert.Same(Rows.Get(bench, row), focused.DataContext);
        var place = focused.TranslatePoint(default, bench.Window)!.Value;
        Assert.InRange(place.Y, 0, bench.Window.Height - focused.Bounds.Height);
    }

    /// <summary>Whoever is on a row with the keyboard would lose it, if every change made new ones.</summary>
    [AvaloniaFact]
    public async Task While_the_state_changes_the_keyboard_stays_where_it_is()
    {
        await using var bench = await OpenAsync(part: SettingsTab.Network);
        var field = Rows.Control<EntryBox>(bench, RowId.SocksPort);
        field.Focus();
        field.Text = "91";

        bench.Tell(Homes.Connected());
        bench.Data.Settings.Update(now => now.With(SettingsRegistry.AmpCache, true));
        bench.Settle();

        Assert.True(field.IsFocused);
        Assert.Equal("91", field.Text);
    }

    [AvaloniaFact]
    public async Task What_the_desktop_cannot_do_is_said()
    {
        await using var bench = await OpenAsync(part: SettingsTab.Network);

        bench.Settings.TellSystemProxy(false);

        Assert.Contains("127.0.0.1:9050", Rows.Get(bench, RowId.SystemProxy).Ui.WhyNot, StringComparison.Ordinal);
        Assert.False(Rows.Control<Switch>(bench, RowId.SystemProxy).IsEffectivelyEnabled);
    }

    /// <summary>Windows asks for the rights, and until somebody answers nothing is switched. A second click must not ask twice.</summary>
    [AvaloniaFact]
    public async Task Tor_only_mode_is_on_when_the_firewall_has_taken_it()
    {
        await using var bench = await OpenAsync();
        var answer = new TaskCompletionSource<Reason?>();
        bench.Connection.OnTorOnly = () => answer.Task;
        var (row, control) = (Rows.Get(bench, RowId.TorOnly), Rows.Control<Switch>(bench, RowId.TorOnly));
        Assert.False(control.IsChecked);

        Click();
        Click();
        Assert.Equal((true, "If Windows asks whether OnionHop may change the network, choose Yes."), (control.IsChecked, row.Ui.Hint));
        Assert.Equal(["Tor-only on"], AskedFor());

        answer.SetResult(null);
        await bench.Settings.SwitchingTorOnly;
        bench.Settle();
        Assert.True(control.IsChecked);
        Assert.StartsWith("Only Tor may use the internet", row.Ui.Hint, StringComparison.Ordinal);

        // The connection says the same a moment later, and somebody can switch it off anywhere.
        bench.Tell(Snapshot.Off with { TorOnly = TorOnlyState.On });
        Assert.True(control.IsChecked);
        bench.Tell(Snapshot.Off);
        Assert.False(control.IsChecked);

        void Click()
        {
            Stage.Click(bench.Window, InView(bench, control));
            bench.Settle();
        }

        IEnumerable<string> AskedFor() => bench.Connection.Calls.Where(call => call.StartsWith("Tor-only", StringComparison.Ordinal));
    }

    /// <summary>Whoever says no has to see that nothing has changed, in both directions.</summary>
    [AvaloniaTheory]
    [InlineData(TorOnlyState.Off, "No admin rights. Tor-only mode stays off.")]
    [InlineData(TorOnlyState.On, "No admin rights. Tor-only mode stays on.")]
    public async Task A_refused_Tor_only_mode_goes_back_and_says_so(TorOnlyState before, string problem)
    {
        await using var bench = await OpenAsync();
        bench.Tell(Snapshot.Off with { TorOnly = before });
        bench.Connection.OnTorOnly = () => Task.FromResult<Reason?>(new Reason(ReasonCode.AdminDeclined));
        var (row, control) = (Rows.Get(bench, RowId.TorOnly), Rows.Control<Switch>(bench, RowId.TorOnly));

        Stage.Click(bench.Window, InView(bench, control));
        await bench.Settings.SwitchingTorOnly;
        bench.Settle();

        Assert.Equal((before == TorOnlyState.On, problem), (control.IsChecked, row.Ui.Problem));
        Assert.Contains(bench.Log, line => line.StartsWith("Tor-only mode could not be switched", StringComparison.Ordinal));
        bench.Settings.IsOpen = false;
        bench.Settings.IsOpen = true;
        Assert.Null(row.Ui.Problem);
    }

    private static AppSettings Settings { get; } = Stage.Settings(system: SystemKind.Windows);

    private static NetworkCard Card(string name, string address) => new(name, "", NetworkInterfaceType.Ethernet, IsUp: true, HasGateway: true, [IPAddress.Parse(address)]);

    /// <summary>A test that fails says which ones, and does not print everything there is.</summary>
    private static IEnumerable<string> Differences(AppSettings a, AppSettings b) => SettingsRegistry.All.Where(setting => a.TextOf(setting) != b.TextOf(setting)).Select(setting => setting.Key);

    private static async Task<AppBench> OpenAsync(AppSettings? settings = null, SettingsTab part = SettingsTab.General, params ImmutableArray<NetworkCard> cards)
    {
        var bench = await AppBench.OpenAsync(settings ?? Settings);
        bench.Cards = cards;
        bench.Window.Show();
        await SettingsPicturesTests.OpenAsync(bench);
        bench.Settings.MarkedTab = part;
        bench.Settle();
        return bench;
    }

    private static List<RowId> Shown(AppBench bench) => [.. Rows.Of(bench).Where(row => row.IsShown).Select(row => row.Row.Id)];

    private static Control InView(AppBench bench, Control control)
    {
        control.BringIntoView();
        bench.Settle();
        return control;
    }

    private static void Press(AppBench bench, PhysicalKey key)
    {
        Stage.Press(bench.Window, key);
        bench.Settle();
    }
}
