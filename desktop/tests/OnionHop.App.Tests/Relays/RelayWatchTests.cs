using Avalonia.Headless.XUnit;
using OnionHop.App.Home;
using OnionHop.App.Shell;
using OnionHop.App.Tests.Home;
using OnionHop.App.Tests.Look;
using OnionHop.App.Tests.Shell;
using OnionHop.App.Tests.Start;
using OnionHop.Core.Connecting;
using OnionHop.Core.Relays;
using OnionHop.Core.Settings;

namespace OnionHop.App.Tests.Relays;

/// <summary>When the running Tor is asked for the list, and what becomes of the last one.</summary>
public sealed class RelayWatchTests
{
    private static readonly RelayList New = new(Homes.Noon, [new Relay(new string('A', 40), "new", "SE", 1_000_000, true, true)]);

    [AvaloniaFact]
    public async Task Each_connection_is_asked_once_and_its_list_is_kept_for_the_next_start()
    {
        await using var bench = await AppBench.OpenAsync();
        var asked = Count(bench, New);
        bench.Tell(Snapshots.Connecting);
        Assert.Empty(asked);
        bench.Tell(Snapshots.Connected);
        bench.Tell(Snapshots.NotCertain);
        Assert.Single(asked);
        Assert.Equal(New, bench.Data.Relays.Current);

        bench.Tell(Snapshots.Reconnecting);
        bench.Tell(Homes.In(new ConnectionState.Connected(Homes.Noon.AddMinutes(5), Way.Direct, null)));
        Assert.Equal(2, asked.Count);
    }

    /// <summary>A failed question must not make an old list look new (3.11).</summary>
    [AvaloniaFact]
    public async Task A_Tor_that_does_not_tell_changes_nothing_about_the_last_list_and_the_page_says_so()
    {
        await using var bench = await OpenAsync(New with { AsOf = Homes.Noon.AddDays(-3) });
        Count(bench, null);
        bench.Tell(Snapshots.Connected);
        Assert.Equal(Homes.Noon.AddDays(-3), bench.Data.Relays.Current.AsOf);
        Assert.Equal("Tor stays connected. New connections use your choice. This list is 3 days old. Tor did not give a new list, so this one stays.", bench.Window.Model.Relays.Hint);
    }

    [AvaloniaFact]
    public async Task The_page_asks_again_only_when_the_list_can_be_a_new_one()
    {
        await using var bench = await AppBench.OpenAsync();
        var asked = Count(bench, New);
        bench.Window.Model.Page = PageKind.Relays;
        Assert.Empty(asked);
        bench.Tell(Snapshots.Connected);
        OpenAgain();
        Assert.Single(asked);
        bench.Time.Advance(TimeSpan.FromMinutes(61));
        OpenAgain();
        Assert.Equal(2, asked.Count);

        void OpenAgain() => (bench.Window.Model.Page, bench.Window.Model.Page) = (PageKind.Home, PageKind.Relays);
    }

    [AvaloniaFact]
    public async Task A_connection_that_comes_while_the_last_one_still_answers_is_asked_too()
    {
        await using var bench = await AppBench.OpenAsync();
        var first = new TaskCompletionSource<RelayList?>();
        var calls = 0;
        bench.Connection.OnReadRelays = _ => ++calls == 1 ? first.Task : Task.FromResult<RelayList?>(New);
        bench.Tell(Snapshots.Connected);
        bench.Tell(Snapshots.Reconnecting);
        bench.Tell(Homes.In(new ConnectionState.Connected(Homes.Noon.AddMinutes(5), Way.Direct, null)));
        Assert.Equal(1, calls);

        first.SetResult(null);
        bench.Settle();
        Assert.Equal(2, calls);
        Assert.Equal(New, bench.Data.Relays.Current);
        Assert.Equal("Tor stays connected. New connections use your choice.", bench.Window.Model.Relays.Hint);
    }

    [AvaloniaFact]
    public async Task Refresh_works_only_while_connected_and_says_for_a_moment_that_the_list_is_new()
    {
        await using var bench = await AppBench.OpenAsync();
        var page = bench.Window.Model.Relays;
        Assert.False(page.CanRefresh);
        var answer = new TaskCompletionSource<RelayList?>();
        bench.Connection.OnReadRelays = _ => answer.Task;
        bench.Tell(Snapshots.Connected);
        Assert.False(page.CanRefresh);
        answer.SetResult(New);
        bench.Settle();
        Assert.True(page.CanRefresh);

        page.RenewCommand.Execute(null);
        Assert.Equal("Up to date", page.RefreshText);
        bench.Time.Advance(HomeViewModel.Moment);
        Stage.Settle();
        Assert.Equal("Refresh", page.RefreshText);

        bench.Connection.OnReadRelays = _ => Task.FromResult<RelayList?>(null);
        page.RenewCommand.Execute(null);
        Assert.Equal("Refresh", page.RefreshText);
        Assert.Contains("Tor did not give a new list", page.Hint, StringComparison.Ordinal);

        bench.Data.Settings.Update(now => now.With(SettingsRegistry.Engine, TorEngineKind.ArtiHop));
        bench.Settle();
        Assert.False(page.CanRefresh);
    }

    internal static async Task<AppBench> OpenAsync(RelayList list, AppSettings? settings = null)
    {
        var bench = await AppBench.OpenAsync(settings);
        bench.Data.Relays.Update(_ => list);
        return bench;
    }

    private static List<int> Count(AppBench bench, RelayList? answer)
    {
        var asked = new List<int>();
        bench.Connection.OnReadRelays = _ =>
        {
            asked.Add(asked.Count);
            return Task.FromResult(answer);
        };
        return asked;
    }
}
