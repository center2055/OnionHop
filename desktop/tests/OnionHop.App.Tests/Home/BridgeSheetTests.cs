using System.Collections.Immutable;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using OnionHop.App.Home;
using OnionHop.App.Languages;
using OnionHop.App.Tests.Look;
using OnionHop.App.Tests.Shell;
using OnionHop.App.Tests.Start;
using OnionHop.Core.Bridges;
using OnionHop.Core.Bridges.Supply;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;

namespace OnionHop.App.Tests.Home;

/// <summary>New bridges after a failure: what is said before anything goes out, and what comes of it.</summary>
public sealed class BridgeSheetTests
{
    /// <summary>One WebTunnel bridge and one without a disguise.</summary>
    internal static ImmutableArray<BridgeLine> Two { get; } = [.. OwnBridges.Read("""
        webtunnel [2001:db8::1]:443 0123456789ABCDEF0123456789ABCDEF01234567 url=https://bridge.example/way
        192.0.2.7:443 ABCDEF0123456789ABCDEF0123456789ABCDEF01
        """).Select(bridge => bridge.Line!)];

    /// <summary>3.9: for somebody who hides Tor from the provider, the name of a server can already be too much.</summary>
    [AvaloniaFact]
    public async Task Nothing_goes_out_before_the_page_has_said_what_the_provider_sees()
    {
        await using var bench = await OpenAsync();
        await PressAsync(bench, "Ask Tor for bridges");

        Assert.DoesNotContain(bench.Connection.Calls, IsQuestion);
        var steps = bench.Home.Sheet!.Steps.Select(step => step.Text).ToList();
        Assert.Contains("Your provider sees no more than a visit to a large website.", steps[0], StringComparison.Ordinal);
        Assert.Contains("Your provider can see that lists of bridges are loaded.", steps[1], StringComparison.Ordinal);
        Assert.Equal(["Ask Tor for bridges", "Load new lists"], Words(bench));
    }

    [AvaloniaFact]
    public async Task The_question_goes_for_the_country_of_the_user_and_through_his_proxy()
    {
        await using var bench = await OpenAsync(settings => settings
            .With(SettingsRegistry.BridgeCountry, "IR").With(SettingsRegistry.UpstreamType, UpstreamProxyType.Socks5).With(SettingsRegistry.UpstreamAddress, new ProxyAddress("proxy.example", 1080)));
        await PressAsync(bench, "Ask Tor for bridges");

        await PressAsync(bench, "Ask Tor for bridges");
        await PressAsync(bench, "Load new lists");

        Assert.Equal(["ask Tor for IR through proxy.example", "load lists for IR through proxy.example"], bench.Connection.Calls.Where(IsQuestion));
    }

    /// <summary>To go without it would show what it is there to hide.</summary>
    [AvaloniaFact]
    public async Task A_proxy_without_an_address_is_not_left_out()
    {
        await using var bench = await OpenAsync(settings => settings.With(SettingsRegistry.UpstreamType, UpstreamProxyType.Socks5));
        await PressAsync(bench, "Ask Tor for bridges");

        await PressAsync(bench, "Load new lists");

        Assert.DoesNotContain(bench.Connection.Calls, IsQuestion);
        Assert.EndsWith("Look at its address, name and password.", bench.Home.Sheet!.Text, StringComparison.Ordinal);
        Assert.Equal(["Check the proxy", "Ask Tor for bridges"], Words(bench));
    }

    [AvaloniaFact]
    public async Task New_bridges_lead_to_another_try_and_the_way_stays()
    {
        await using var bench = await OpenAsync(settings => settings.With(SettingsRegistry.Bridges, BridgeUse.WebTunnel));
        bench.Connection.OnAskTor = _ => Task.FromResult<TorsAnswer?>(new TorsAnswer.Bridges(Two, IsClockWrong: false));
        await PressAsync(bench, "Ask Tor for bridges");
        await PressAsync(bench, "Ask Tor for bridges");
        Assert.Equal(("Tor has sent 2 bridges.", ""), (bench.Home.Sheet!.Text, bench.Home.Sheet.After));

        await PressAsync(bench, "Try again");

        Assert.Equal((null, "connect", BridgeUse.WebTunnel), (bench.Home.Sheet, bench.Connection.Calls[^1], bench.Data.Settings.Current.Get(SettingsRegistry.Bridges)));
    }

    /// <summary>
    /// #70: whoever wants only their own bridges gets others only after a sentence that says so. And whoever has chosen
    /// bridges never reaches Tor directly because of it, because the provider would see that.
    /// </summary>
    [AvaloniaTheory]
    [InlineData(BridgeUse.Own, false, BridgeUse.Always, "Always with a bridge")]
    [InlineData(BridgeUse.Own, true, BridgeUse.Always, "Always with a bridge")]
    [InlineData(BridgeUse.Obfs4, false, BridgeUse.Always, "Always with a bridge")]
    [InlineData(BridgeUse.Never, false, BridgeUse.Automatic, "Smart Connect")]
    public async Task A_way_that_would_not_use_them_changes_only_after_it_was_said(BridgeUse chosen, bool isClockWrong, BridgeUse wider, string name)
    {
        await using var bench = await OpenAsync(settings => settings.With(SettingsRegistry.Bridges, chosen));
        bench.Connection.OnAskTor = _ => Task.FromResult<TorsAnswer?>(new TorsAnswer.Bridges(Two, isClockWrong));
        await PressAsync(bench, "Ask Tor for bridges");
        await PressAsync(bench, "Ask Tor for bridges");

        Assert.Contains(name, bench.Home.Sheet!.After, StringComparison.Ordinal);
        Assert.Equal(chosen, bench.Data.Settings.Current.Get(SettingsRegistry.Bridges));

        await PressAsync(bench, "Try again");
        Assert.Equal((wider, "connect"), (bench.Data.Settings.Current.Get(SettingsRegistry.Bridges), bench.Connection.Calls[^1]));
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Whoever_closes_the_sheet_or_connects_does_not_wait_for_an_answer(bool connects)
    {
        await using var bench = await OpenAsync();
        var isOver = false;
        bench.Connection.OnAskTor = async cancel =>
        {
            try
            {
                await Task.Delay(Timeout.Infinite, cancel);
                return null;
            }
            finally
            {
                isOver = true;
            }
        };
        await PressAsync(bench, "Ask Tor for bridges");
        var asking = PressAsync(bench, "Ask Tor for bridges");
        Assert.Equal(["Cancel"], Words(bench));

        if (connects) bench.Tell(Snapshots.Connecting);
        else await PressAsync(bench, "Cancel");
        bench.Settle();

        Assert.Equal((true, null), (isOver, bench.Home.Sheet));
        await asking;
    }

    /// <summary>The end of the connection takes the question back, and not the sheet. An error after it would be a crash with a report.</summary>
    [AvaloniaFact]
    public async Task Whoever_quits_while_it_asks_gets_a_clean_end()
    {
        await using var bench = await OpenAsync();
        var answer = new TaskCompletionSource<TorsAnswer?>();
        bench.Connection.OnAskTor = _ => answer.Task;
        await PressAsync(bench, "Ask Tor for bridges");
        var asking = PressAsync(bench, "Ask Tor for bridges");

        var hasHeard = bench.App.Take("shutdown");
        answer.SetCanceled(TestContext.Current.CancellationToken);
        bench.Settle();
        await Task.WhenAll(asking, hasHeard, bench.Ending.RunAsync());
        bench.Settle();

        Assert.True(bench.HasLeft);
    }

    /// <summary>Each step of it is a new sheet, and the button that had the focus goes with the old one.</summary>
    [AvaloniaFact]
    public async Task Escape_leads_back_from_every_step()
    {
        await using var bench = await OpenAsync();
        var answer = new TaskCompletionSource<TorsAnswer?>();
        bench.Connection.OnAskTor = _ => answer.Task;
        await PressAsync(bench, "Ask Tor for bridges");
        bench.Settle();
        var asking = PressAsync(bench, "Ask Tor for bridges");
        bench.Settle();
        answer.SetResult(new TorsAnswer.Bridges(Two, IsClockWrong: false));
        await asking;
        bench.Settle();
        Assert.Equal("Try again", (bench.Window.FocusManager!.GetFocusedElement() as Button)?.Content);

        Stage.Press(bench.Window, PhysicalKey.Escape);

        Assert.Null(bench.Home.Sheet);
    }

    /// <summary>Giving up takes a moment, and the answer can come in that moment.</summary>
    [AvaloniaFact]
    public async Task The_answer_to_a_question_that_was_given_up_is_not_the_answer_to_the_next_one()
    {
        await using var bench = await OpenAsync();
        TaskCompletionSource<TorsAnswer?> first = new(), second = new();
        bench.Connection.OnAskTor = _ => first.Task;
        await PressAsync(bench, "Ask Tor for bridges");
        var given = PressAsync(bench, "Ask Tor for bridges");
        await PressAsync(bench, "Cancel");

        bench.Connection.OnAskTor = _ => second.Task;
        await PressAsync(bench, "Ask Tor for bridges");
        var wanted = PressAsync(bench, "Ask Tor for bridges");
        first.SetResult(new TorsAnswer.NoAnswer(null));
        await given;
        Assert.Equal(["Cancel"], Words(bench));

        second.SetResult(new TorsAnswer.Bridges(Two, IsClockWrong: false));
        await wanted;
        Assert.Equal("Tor has sent 2 bridges.", bench.Home.Sheet!.Text);
    }

    /// <summary>Between the click and the question a connection can have begun. Then nothing goes past Tor.</summary>
    [AvaloniaFact]
    public async Task A_refusal_leads_back_to_the_page()
    {
        await using var bench = await OpenAsync();
        bench.Connection.Lists = null;
        await PressAsync(bench, "Ask Tor for bridges");

        await PressAsync(bench, "Load new lists");

        Assert.Null(bench.Home.Sheet);
    }

    [Fact]
    public void Every_answer_is_told_and_says_what_can_be_done_next()
    {
        Assert.Equal("Tor has sent 2 bridges. The clock of this computer is wrong, and many bridges do not work then. Set it first. / Set the clock, Try again", Said(new BridgeNews.FromTor(new TorsAnswer.Bridges(Two, IsClockWrong: true))));
        Assert.Equal("Tor has no bridges for you right now. / Load new lists", Said(new BridgeNews.FromTor(new TorsAnswer.Bridges([], IsClockWrong: false))));
        Assert.Equal("Tor did not answer. Try it again later or load the lists. / Ask Tor for bridges, Load new lists", Said(new BridgeNews.FromTor(new TorsAnswer.NoAnswer(null))));
        Assert.Equal("The clock is wrong. Tor needs the right time. / Set the clock, Ask Tor for bridges", Said(new BridgeNews.FromTor(new TorsAnswer.NoAnswer(new Reason(ReasonCode.ClockWrong)))));
        Assert.Equal("New lists of bridges are here. / Try again", Said(new BridgeNews.Lists(LoadResult.Loaded)));
        Assert.Equal("The lists here are less than an hour old. There are no newer ones yet. / Ask Tor for bridges", Said(new BridgeNews.Lists(LoadResult.UpToDate)));
        Assert.Equal("No list came. The bridges that were there before still count. / Ask Tor for bridges, Load new lists", Said(new BridgeNews.Lists(LoadResult.Failed)));

        static string Said(BridgeNews news)
        {
            var sheet = BridgeSheet.Of(news, new HomeCase(Snapshots.Off, Homes.Settings(), Homes.Facts), Texts.Of(Language.English));
            Assert.True(sheet.Buttons[0].IsNext);
            return $"{sheet.Text} / {string.Join(", ", sheet.Buttons.Select(button => button.Text))}";
        }
    }

    private static bool IsQuestion(string call) => call.StartsWith("ask", StringComparison.Ordinal) || call.StartsWith("load", StringComparison.Ordinal);

    private static IEnumerable<string> Words(AppBench bench) => bench.Home.Sheet!.Buttons.Select(button => button.Text);

    /// <summary>A button of the sheet, or of the page if there is none.</summary>
    private static Task PressAsync(AppBench bench, string word) =>
        bench.Home.DoCommand.ExecuteAsync((bench.Home.Sheet?.Buttons ?? bench.Home.Ui.Buttons).Single(button => button.Text == word));

    private static async Task<AppBench> OpenAsync(Func<AppSettings, AppSettings>? change = null)
    {
        var bench = await AppBench.OpenAsync(change?.Invoke(Stage.Settings()));
        await bench.App.OpenAsync(isInTray: false);
        bench.Tell(Homes.Failed(ReasonCode.NothingAnswered, Homes.Try(Homes.Snowflake, AttemptResult.Failed, 5, ReasonCode.NothingAnswered)));
        return bench;
    }
}
