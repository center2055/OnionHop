using Avalonia.Headless.XUnit;
using OnionHop.App.Start;
using OnionHop.App.Tests.Start;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;

namespace OnionHop.App.Tests.Apps;

/// <summary>Rules that change while a connection stands: every new set of them starts the tunnel anew, so quick clicks count as one.</summary>
public sealed class ChangedRulesTests
{
    [AvaloniaFact]
    public async Task Several_clicks_one_after_the_other_reach_the_connection_once()
    {
        await using var bench = await ConnectedAsync();

        bench.Apps.Rows[0].TakeCommand.Execute(TrafficPath.Blocked);
        bench.Settle();
        bench.Time.Advance(RunningApp.UntilRulesCount / 2);
        bench.Apps.Rows[1].TakeCommand.Execute(TrafficPath.Direct);
        bench.Settle();
        bench.Time.Advance(RunningApp.UntilRulesCount / 2);
        bench.Settle();
        Assert.Empty(bench.Connection.Calls);
        Assert.StartsWith("The connection takes over the change in a moment.", bench.Apps.Ui.Force, StringComparison.Ordinal);

        Wait(bench);
        Assert.Equal(["apply"], bench.Connection.Calls);
        Assert.Equal([TrafficPath.Blocked, TrafficPath.Direct], Assert.IsType<Coverage.SomeApps>(bench.Connection.Request!.Coverage).Apps[..2].Select(rule => rule.Path));

        Wait(bench);
        Assert.Equal(["apply"], bench.Connection.Calls);
    }

    [AvaloniaFact]
    public async Task Another_setting_does_not_wait_and_takes_the_rules_with_it()
    {
        await using var bench = await ConnectedAsync();

        bench.Apps.Rows[0].TakeCommand.Execute(TrafficPath.Blocked);
        bench.Settle();
        bench.Data.Settings.Update(now => now.With(SettingsRegistry.ExitCountry, "SE"));
        bench.Settle();
        Assert.Equal(["apply"], bench.Connection.Calls);
        Assert.Equal(TrafficPath.Blocked, Assert.IsType<Coverage.SomeApps>(bench.Connection.Request!.Coverage).Apps[0].Path);

        Wait(bench);
        Assert.Equal(["apply"], bench.Connection.Calls);

        // The country is known by now, so this is again only a rule.
        bench.Apps.Rows[0].TakeCommand.Execute(TrafficPath.Direct);
        bench.Settle();
        Assert.Equal(["apply"], bench.Connection.Calls);
        Wait(bench);
        Assert.Equal(["apply", "apply"], bench.Connection.Calls);
    }

    /// <summary>The answer is there before the window hears that the tunnel begins again.</summary>
    [AvaloniaFact]
    public async Task Nobody_reads_that_new_rules_count_before_the_tunnel_has_them()
    {
        await using var bench = await ConnectedAsync();
        var connected = bench.Connection.Current;
        bench.Connection.WhyNot = _ =>
        {
            bench.Connection.Tell(connected with { Tunnel = TunnelCarrying.No });
            return null;
        };
        bench.Data.Settings.Update(now => now.With(SettingsRegistry.Sites, AppSamples.Sites[..1]));
        bench.Settle();

        List<string> said = [];
        bench.Apps.PropertyChanged += (_, _) => said.Add(bench.Apps.Ui.Force);
        Wait(bench);
        Assert.Equal(["apply"], bench.Connection.Calls);
        Assert.NotEmpty(said);
        Assert.DoesNotContain(said, words => words.StartsWith("These rules count now.", StringComparison.Ordinal));

        bench.Tell(connected);
        Assert.StartsWith("These rules count now.", bench.Apps.Ui.Force, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Without_a_connection_nobody_is_told_and_the_next_one_has_the_new_rules()
    {
        await using var bench = await AppSamples.OpenAsync();
        bench.Page();

        bench.Apps.Rows[0].TakeCommand.Execute(TrafficPath.Blocked);
        Wait(bench);
        Assert.Empty(bench.Connection.Calls);

        await bench.Home.PressCommand.ExecuteAsync(null);
        Assert.Equal(TrafficPath.Blocked, Assert.IsType<Coverage.SomeApps>(bench.Connection.Request!.Coverage).Apps[0].Path);
    }

    [AvaloniaFact]
    public async Task Rules_that_the_connection_refuses_are_said_on_the_page_and_the_old_ones_count()
    {
        await using var bench = await ConnectedAsync();
        bench.Connection.WhyNot = _ => new Reason(ReasonCode.TunnelStartFailed);

        bench.Apps.Rows[0].TakeCommand.Execute(TrafficPath.Blocked);
        bench.Settle();
        Wait(bench);

        Assert.Equal("", bench.Apps.Ui.Force);
        Assert.EndsWith("The connection goes on as before.", Assert.Single(bench.Apps.Ui.Notices).Text, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task A_program_that_does_not_run_stays_in_the_list_and_in_the_plan()
    {
        await using var bench = await AppSamples.OpenAsync();
        bench.Outside.Apps.There = [];
        bench.Page().Open();
        bench.Settle();
        Assert.Equal(5, bench.Apps.Rows.Count);

        await bench.Home.PressCommand.ExecuteAsync(null);
        Assert.Equal(AppSamples.Five.AsEnumerable(), Assert.IsType<Coverage.SomeApps>(bench.Connection.Request!.Coverage).Apps);
    }

    private static async Task<AppBench> ConnectedAsync()
    {
        var bench = await AppSamples.OpenAsync();
        await bench.Home.PressCommand.ExecuteAsync(null);
        bench.Tell(AppSamples.Connected(bench.Data.Settings.Current));
        bench.Connection.Calls.Clear();
        bench.Page();
        return bench;
    }

    private static void Wait(AppBench bench)
    {
        bench.Time.Advance(RunningApp.UntilRulesCount);
        bench.Settle();
        bench.Settle();
    }
}
