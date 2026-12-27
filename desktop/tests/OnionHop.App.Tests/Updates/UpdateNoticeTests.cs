using System.Net;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using OnionHop.App.Start;
using OnionHop.App.Tests.Home;
using OnionHop.App.Tests.Look;
using OnionHop.App.Tests.Shell;
using OnionHop.App.Tests.Start;
using OnionHop.App.Updates;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;

namespace OnionHop.App.Tests.Updates;

/// <summary>When the whole app asks for a new version, what it asks, and what it shows then.</summary>
public sealed class UpdateNoticeTests
{
    private const string Latest = "9050 https://github.com/center2055/OnionHop/releases/latest";

    [AvaloniaFact]
    public async Task A_newer_version_is_a_button_in_the_menu_that_opens_its_page()
    {
        await using var bench = await OpenAsync();
        bench.Outside.Answer = _ => LeadsTo("https://github.com/center2055/OnionHop/releases/tag/v4.0.1");
        Assert.False(Button(bench).IsVisible);

        await WaitAsync(bench, UpdateNotice.HeadStart);

        Assert.Equal([Latest], bench.Outside.Asked);
        Assert.Equal((true, "Version 4.0.1 is out"), (Button(bench).IsVisible, bench.Window.Model.UpdateText));
        Button(bench).Command!.Execute(null);
        Assert.Equal(["https://github.com/center2055/OnionHop/releases/tag/v4.0.1"], bench.Outside.Opened);
    }

    /// <summary>Without Tor the question would tell GitHub who uses OnionHop, and in which country.</summary>
    [AvaloniaFact]
    public async Task By_itself_it_only_asks_through_a_Tor_that_is_certain()
    {
        await using var bench = await AppBench.OpenAsync();
        await bench.App.OpenAsync(isInTray: false);
        foreach (var state in new[] { Snapshots.Off, Snapshots.Connecting, Snapshots.Checking, Homes.Connected() with { Tunnel = TunnelCarrying.NotSure }, Homes.Connected() with { Ports = null }, Snapshots.Reconnecting, Snapshots.Failed })
        {
            bench.Tell(state);
            await WaitAsync(bench, UpdateNotice.HeadStart * 2);
        }

        Assert.Empty(bench.Outside.Asked);
    }

    /// <summary>Without the window, which would draw the time of a whole day second by second.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Once_a_day_is_enough_also_with_many_connections_and_without_an_answer(bool isAnswered)
    {
        var folder = Directory.CreateTempSubdirectory("onionhop-news-");
        var outside = new FakeOutside(folder.FullName, new FirstOpening(IsNew: false, Taken: null));
        if (isAnswered) outside.Answer = _ => LeadsTo("https://github.com/center2055/OnionHop/releases/tag/v4.0.0");
        var (time, log, answers) = (new FakeTimeProvider(Homes.Noon), new List<string>(), 0);

        // Each round is another connection, with a program that has started again.
        for (var round = 0; round < 3; round++)
        {
            using var stop = new CancellationTokenSource();
            var notice = new UpdateNotice(outside.Parts.Web, folder.FullName, "v4.0.0", time, log.Add);
            var asking = notice.KeepAskingAsync(9050, UpdateChannel.Stable, () => answers++, stop.Token);
            for (var hour = 0; hour < 11; hour++) time.Advance(TimeSpan.FromHours(1));
            await stop.CancelAsync();
            await asking;
        }

        // At noon, and at noon of the next day.
        Assert.Equal([Latest, Latest], outside.Asked);
        Assert.Equal((2, isAnswered ? 0 : 2), (answers, log.Count));
        Assert.All(log, line => Assert.StartsWith("The question for a new version got no answer", line, StringComparison.Ordinal));
        folder.Delete(recursive: true);
    }

    /// <summary>The clock was wrong for a moment, and the day of the last question lies years ahead.</summary>
    [Fact]
    public async Task A_date_that_lies_ahead_does_not_silence_it()
    {
        var folder = Directory.CreateTempSubdirectory("onionhop-news-");
        var outside = new FakeOutside(folder.FullName, new FirstOpening(IsNew: false, Taken: null)) { Answer = _ => LeadsTo("https://github.com/center2055/OnionHop/releases/tag/v4.0.1") };
        var time = new FakeTimeProvider(Homes.Noon.AddYears(5));
        await new UpdateNotice(outside.Parts.Web, folder.FullName, "v4.0.0", time, _ => { }).AskAsync(9050, UpdateChannel.Stable, CancellationToken.None);

        time = new FakeTimeProvider(Homes.Noon);
        using var stop = new CancellationTokenSource();
        var asking = new UpdateNotice(outside.Parts.Web, folder.FullName, "v4.0.0", time, _ => { }).KeepAskingAsync(9050, UpdateChannel.Stable, () => { }, stop.Token);
        time.Advance(UpdateNotice.HeadStart);
        await stop.CancelAsync();
        await asking;

        Assert.Equal([Latest, Latest], outside.Asked);
        folder.Delete(recursive: true);
    }

    /// <summary>A full disk, or a folder that nobody may write to. It asked every half minute then.</summary>
    [Fact]
    public async Task Once_a_day_is_enough_also_when_the_answer_cannot_be_saved()
    {
        var outside = new FakeOutside("", new FirstOpening(IsNew: false, Taken: null)) { Answer = _ => LeadsTo("https://github.com/center2055/OnionHop/releases/tag/v4.0.1") };
        var time = new FakeTimeProvider(Homes.Noon);
        using var stop = new CancellationTokenSource();
        var notice = new UpdateNotice(outside.Parts.Web, Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}", "not there"), "v4.0.0", time, _ => { });

        var asking = notice.KeepAskingAsync(9050, UpdateChannel.Stable, () => { }, stop.Token);
        for (var minute = 0; minute < 60; minute++) time.Advance(TimeSpan.FromMinutes(1));
        await stop.CancelAsync();
        await asking;

        Assert.Equal([Latest], outside.Asked);
        Assert.Equal("v4.0.1", notice.Known(UpdateChannel.Stable));
    }

    /// <summary>Tor stops in the middle of the question, and both are told at once.</summary>
    [Fact]
    public async Task A_question_that_breaks_off_with_the_connection_does_not_count()
    {
        var thinking = new TaskCompletionSource();
        var outside = new FakeOutside("", new FirstOpening(IsNew: false, Taken: null)) { Thinking = thinking.Task };
        var log = new List<string>();
        using var stop = new CancellationTokenSource();
        var window = new BusyWindow();
        var notice = new UpdateNotice(outside.Parts.Web, Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}"), "v4.0.0", new FakeTimeProvider(Homes.Noon), log.Add);
        var asking = window.On(() => notice.AskAsync(9050, UpdateChannel.Stable, stop.Token));

        await Task.Run(() => thinking.SetException(new HttpRequestException("The proxy is gone.")), TestContext.Current.CancellationToken);
        await stop.CancelAsync();
        window.GoOn();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => asking);
        Assert.Empty(log);
    }

    [AvaloniaFact]
    public async Task A_connection_that_ends_early_is_not_used_for_it()
    {
        await using var bench = await OpenAsync();
        await WaitAsync(bench, UpdateNotice.HeadStart / 2);
        bench.Tell(Snapshots.Reconnecting);
        await WaitAsync(bench, UpdateNotice.HeadStart);

        Assert.Empty(bench.Outside.Asked);
    }

    [AvaloniaFact]
    public async Task Whoever_does_not_want_it_is_never_asked_for_and_sees_nothing()
    {
        await using var bench = await OpenAsync(Stage.Settings().With(SettingsRegistry.UpdateNotice, false));
        bench.Outside.Answer = _ => LeadsTo("https://github.com/center2055/OnionHop/releases/tag/v4.0.1");
        await WaitAsync(bench, UpdateNotice.HeadStart);
        Assert.Empty(bench.Outside.Asked);

        bench.Data.Settings.Update(settings => settings.With(SettingsRegistry.UpdateNotice, true));
        await WaitAsync(bench, UpdateNotice.HeadStart);
        Assert.Equal("Version 4.0.1 is out", bench.Window.Model.UpdateText);

        bench.Data.Settings.Update(settings => settings.With(SettingsRegistry.UpdateNotice, false));
        bench.Settle();
        Assert.Null(bench.Window.Model.UpdateText);
    }

    /// <summary>GitHub knows no "newest unfinished version", so all tags are read. Those of the Android app stand there too (3.13).</summary>
    [AvaloniaFact]
    public async Task Whoever_wants_previews_hears_of_the_newest_tag_of_the_desktop()
    {
        await using var bench = await OpenAsync(Stage.Settings().With(SettingsRegistry.UpdateChannel, UpdateChannel.Preview));
        bench.Outside.Answer = _ => HomeViewModelTests.Says("001e# service=git-upload-pack\n0000\n003f1a2b refs/tags/android-v7.0.0\n003f1a2b refs/tags/v4.1.0-beta.1\n003f1a2b refs/tags/v4.1.0-beta.1^{}\n003f1a2b refs/tags/v4.0.2\n003f1a2b refs/tags/v8.0-android\n");

        await WaitAsync(bench, UpdateNotice.HeadStart);
        Assert.Equal(["9050 https://github.com/center2055/OnionHop.git/info/refs?service=git-upload-pack"], bench.Outside.Asked);
        Assert.Equal("Version 4.1.0-beta.1 is out", bench.Window.Model.UpdateText);

        // Both answers are kept, so another choice needs no new question.
        bench.Data.Settings.Update(settings => settings.With(SettingsRegistry.UpdateChannel, UpdateChannel.Stable));
        bench.Settle();
        Assert.Equal("Version 4.0.2 is out", bench.Window.Model.UpdateText);
        Assert.Single(bench.Outside.Asked);
    }

    /// <summary>Whoever runs a preview and has chosen nothing would not hear of the next one, and nobody else is told of them.</summary>
    [AvaloniaTheory]
    [InlineData("v3.99.0", null, "Version 3.99.1 is out")]
    [InlineData("v4.1.0-beta.1", null, "Version 4.1.0-beta.2 is out")]
    [InlineData("v3.99.0", UpdateChannel.Stable, null)]
    [InlineData("v3.98.0", null, null)]
    [InlineData("v3.98.0", UpdateChannel.Preview, "Version 3.99.1 is out")]
    public async Task A_running_preview_hears_of_previews_until_the_user_has_chosen(string version, UpdateChannel? chosen, string? told)
    {
        await using var bench = await OpenAsync(Stage.Settings().With(SettingsRegistry.UpdateChannel, chosen), version);
        bench.Outside.Answer = question => question.AbsolutePath.EndsWith("latest", StringComparison.Ordinal)
            ? LeadsTo("https://github.com/center2055/OnionHop/releases/tag/v3.13.1")
            : HomeViewModelTests.Says($"003f1a2b refs/tags/v3.13.1\n003f1a2b refs/tags/{(version[1] == '3' ? "v3.99.1" : "v4.1.0-beta.2")}\n");

        await WaitAsync(bench, UpdateNotice.HeadStart);

        Assert.Equal(told, bench.Window.Model.UpdateText);
    }

    /// <summary>The answer about finished versions says nothing about the others, and the choice would only count on the next day.</summary>
    [AvaloniaFact]
    public async Task Whoever_chooses_previews_does_not_wait_until_tomorrow()
    {
        await using var bench = await OpenAsync();
        bench.Outside.Answer = question => question.AbsolutePath.EndsWith("latest", StringComparison.Ordinal)
            ? LeadsTo("https://github.com/center2055/OnionHop/releases/tag/v4.0.0")
            : HomeViewModelTests.Says("003f1a2b refs/tags/v4.1.0-beta.1\n");
        await WaitAsync(bench, UpdateNotice.HeadStart);
        Assert.Null(bench.Window.Model.UpdateText);

        bench.Data.Settings.Update(settings => settings.With(SettingsRegistry.UpdateChannel, UpdateChannel.Preview));
        await WaitAsync(bench, UpdateNotice.HeadStart);
        Assert.Equal("Version 4.1.0-beta.1 is out", bench.Window.Model.UpdateText);

        // There and back again asks nobody.
        bench.Data.Settings.Update(settings => settings.With(SettingsRegistry.UpdateChannel, UpdateChannel.Stable));
        await WaitAsync(bench, UpdateNotice.HeadStart);
        bench.Data.Settings.Update(settings => settings.With(SettingsRegistry.UpdateChannel, UpdateChannel.Preview));
        await WaitAsync(bench, UpdateNotice.HeadStart);
        Assert.Equal(2, bench.Outside.Asked.Count);
    }

    /// <summary>GitHub calls a release of the Android app the newest one, if nobody has told it otherwise (3.13).</summary>
    [AvaloniaFact]
    public async Task Behind_a_release_of_the_Android_app_the_one_of_the_desktop_is_found()
    {
        await using var bench = await OpenAsync();
        bench.Outside.Answer = question => question.AbsolutePath.EndsWith("latest", StringComparison.Ordinal)
            ? LeadsTo("https://github.com/center2055/OnionHop/releases/tag/android-9")
            : HomeViewModelTests.Says("003f1a2b refs/tags/android-9\n003f1a2b refs/tags/v4.0.1\n003f1a2b refs/tags/v4.99.1\n");

        await WaitAsync(bench, UpdateNotice.HeadStart);

        Assert.Equal("Version 4.0.1 is out", bench.Window.Model.UpdateText);
    }

    [AvaloniaTheory]
    [InlineData("https://evil.local/center2055/OnionHop/releases/tag/v9.0.0")]
    [InlineData("https://github.com/center2055/OnionHop/releases/tag/android-v9.0.0")]
    [InlineData("https://github.com/center2055/OnionHop/releases")]
    [InlineData(null)]
    public async Task An_odd_answer_is_no_update(string? place)
    {
        await using var bench = await OpenAsync();
        bench.Outside.Answer = _ => LeadsTo(place);

        await WaitAsync(bench, UpdateNotice.HeadStart);

        Assert.Null(bench.Window.Model.UpdateText);
        Assert.Empty(bench.Outside.Opened);
    }

    [AvaloniaFact]
    public async Task A_click_asks_at_once_but_only_through_Tor()
    {
        await using var bench = await OpenAsync(Stage.Settings().With(SettingsRegistry.UpdateNotice, false));
        bench.Outside.Answer = _ => LeadsTo("https://github.com/center2055/OnionHop/releases/tag/v4.0.0");
        Assert.True(await bench.App.Updates.AskNowAsync());
        Assert.Equal([Latest], bench.Outside.Asked);

        bench.Tell(Snapshots.Off);
        Assert.False(await bench.App.Updates.AskNowAsync());
        Assert.Single(bench.Outside.Asked);
    }

    private static async Task<AppBench> OpenAsync(AppSettings? settings = null, string version = "v4.0.0")
    {
        var bench = await AppBench.OpenAsync(settings, version: version);
        await bench.App.OpenAsync(isInTray: false);
        bench.Tell(Homes.Connected());
        return bench;
    }

    private static async Task WaitAsync(AppBench bench, TimeSpan pause)
    {
        bench.Settle();
        bench.Time.Advance(pause);

        // The answer comes on other threads and is written into a file.
        for (var i = 0; i < 5; i++)
        {
            await Task.Yield();
            bench.Settle();
        }
    }

    private static Button Button(AppBench bench) => bench.Window.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "NewVersion");

    private static HttpResponseMessage LeadsTo(string? place)
    {
        var answer = new HttpResponseMessage(HttpStatusCode.Found);
        if (place is not null) answer.Headers.Location = new Uri(place);
        return answer;
    }
}
