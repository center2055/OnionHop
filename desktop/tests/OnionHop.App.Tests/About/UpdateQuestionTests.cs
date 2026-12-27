using Avalonia.Headless.XUnit;
using OnionHop.App.About;
using OnionHop.App.Shell;
using OnionHop.App.Tests.Home;
using OnionHop.App.Tests.Look;
using OnionHop.App.Tests.Shell;
using OnionHop.App.Tests.Start;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;

namespace OnionHop.App.Tests.About;

/// <summary>The button "Check for updates". Nobody learns that this user has OnionHop without their yes.</summary>
public sealed class UpdateQuestionTests
{
    private const string Latest = "https://github.com/center2055/OnionHop/releases/latest";
    private const string ThroughTor = $"9050 updates {Latest}";
    private const string Tag = "https://github.com/center2055/OnionHop/releases/tag/";

    [AvaloniaTheory]
    [InlineData("v4.0.0", "This is the newest version.", "Check")]
    [InlineData("v4.0.1", "Version 4.0.1 is out", "Open its page")]
    [InlineData(null, "GitHub could not be asked. Try again later.", "Check")]
    public async Task While_connected_it_asks_through_Tor_and_says_the_answer_in_words(string? newest, string words, string button)
    {
        await using var bench = await ShowAsync(Homes.Connected());
        bench.Outside.Answer = newest is null ? null : _ => Tag + newest;
        Assert.Null(Page(bench).UpdateHint);

        await PressAsync(bench);

        Assert.Equal([ThroughTor], bench.Outside.Asked);
        Assert.Equal((words, button), (Page(bench).UpdateHint, Page(bench).UpdateButton));
    }

    [AvaloniaFact]
    public async Task A_new_version_opens_as_a_page_in_the_browser_and_is_not_asked_for_again()
    {
        await using var bench = await ShowAsync(Homes.Connected());
        bench.Outside.Answer = _ => $"{Tag}v4.0.1";
        await PressAsync(bench);
        await PressAsync(bench);
        Assert.Equal([$"{Tag}v4.0.1"], bench.Outside.Opened);
        Assert.Single(bench.Outside.Asked);

        // It is known now, so the page says it at once when the user comes back.
        bench.Window.Model.Page = PageKind.Home;
        bench.Window.Model.Page = PageKind.About;
        Assert.Equal("Version 4.0.1 is out", Page(bench).UpdateHint);
    }

    [AvaloniaFact]
    public async Task Without_a_connection_it_says_who_would_see_the_user_and_asks_only_after_a_second_yes()
    {
        await using var bench = await ShowAsync(Snapshots.Off);
        bench.Outside.Answer = _ => $"{Tag}v4.0.0";
        await PressAsync(bench);
        Assert.Empty(bench.Outside.Asked);
        Assert.Equal(("You are not connected, so GitHub would see your address.", "Ask anyway"), (Page(bench).UpdateHint, Page(bench).UpdateButton));

        await PressAsync(bench);
        Assert.Equal([Latest], bench.Outside.Asked);
        Assert.Equal("This is the newest version.", Page(bench).UpdateHint);

        // The yes was for one question.
        await PressAsync(bench);
        Assert.Single(bench.Outside.Asked);
    }

    [AvaloniaFact]
    public async Task The_yes_counts_only_for_the_state_in_which_it_was_asked_for()
    {
        await using var bench = await ShowAsync(Snapshots.Off);
        await PressAsync(bench);
        bench.Tell(Snapshots.Connecting);
        Assert.Null(Page(bench).UpdateHint);

        await PressAsync(bench);
        Assert.Equal("Not while the connection is changing. Try again in a moment.", Page(bench).UpdateHint);
        Assert.Empty(bench.Outside.Asked);

        bench.Tell(Homes.Connected());
        Assert.Null(Page(bench).UpdateHint);
        await PressAsync(bench);
        Assert.Equal([ThroughTor], bench.Outside.Asked);

        bench.Tell(Snapshots.Off);
        await PressAsync(bench);
        Assert.Single(bench.Outside.Asked);
    }

    [AvaloniaFact]
    public async Task While_Tor_is_away_nothing_is_asked_past_it()
    {
        await using var bench = await ShowAsync(Snapshots.Reconnecting);
        await PressAsync(bench);
        await PressAsync(bench);
        Assert.Empty(bench.Outside.Asked);
    }

    [AvaloniaTheory]
    [InlineData("proxy.example", new[] { $"through proxy.example {Latest}" })]
    [InlineData(null, new string[0])]
    public async Task Whoever_has_a_proxy_goes_through_it_or_not_at_all(string? host, string[] asked)
    {
        var settings = Stage.Settings().With(SettingsRegistry.UpstreamType, UpstreamProxyType.Https).With(SettingsRegistry.UpstreamAddress, host is null ? null : new ProxyAddress(host, 3128));
        await using var bench = await ShowAsync(Snapshots.Off, settings);
        await PressAsync(bench);
        Assert.Equal("You are not connected, so GitHub would see the address of your proxy.", Page(bench).UpdateHint);
        await PressAsync(bench);
        Assert.Equal(asked, bench.Outside.Asked);
        Assert.Equal("GitHub could not be asked. Try again later.", Page(bench).UpdateHint);
    }

    [AvaloniaFact]
    public async Task While_it_asks_the_button_waits()
    {
        await using var bench = await ShowAsync(Homes.Connected());
        var answer = new TaskCompletionSource();
        bench.Outside.Thinking = answer.Task;
        var asking = Page(bench).CheckCommand.ExecuteAsync(null);
        Assert.Equal(("Asking GitHub", false), (Page(bench).UpdateHint, Page(bench).CheckCommand.CanExecute(null)));

        answer.SetResult();
        await asking;
        Assert.True(Page(bench).CheckCommand.CanExecute(null));
    }

    private static AboutViewModel Page(AppBench bench) => AboutPageTests.Page(bench);

    private static async Task<AppBench> ShowAsync(Snapshot now, AppSettings? settings = null)
    {
        var bench = await AboutPageTests.ShowAsync(settings);
        bench.Tell(now);
        return bench;
    }

    private static async Task PressAsync(AppBench bench)
    {
        await Page(bench).CheckCommand.ExecuteAsync(null);
        bench.Settle();
    }
}
