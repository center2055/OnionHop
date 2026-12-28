using OnionHop.Core.Connecting;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Connecting;

/// <summary>What a tunnel leaves on the computer when its helper is gone, who says so, and who takes it away.</summary>
public sealed class TunnelLeftoversTests
{
    private static readonly Reason HasEnded = new(ReasonCode.TunnelStopped, "The helper has ended.");

    /// <summary>In 3.13 nobody knew why the network was broken.</summary>
    [Fact]
    public async Task A_helper_that_is_killed_leaves_something_until_the_user_has_it_repaired()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(ConnectionBench.Whole);
        bench.Helper.Lose(HasEnded);
        await bench.FailureAsync();
        Assert.Equal((true, true), (bench.Service.Current.CleanUpNeeded, bench.Service.Current.RepairNeeded));

        // Going back to Off is not enough, and no question comes for it.
        await bench.DisconnectAsync();
        Assert.Equal((true, true), (bench.Service.Current.CleanUpNeeded, bench.Service.Current.RepairNeeded));
        Assert.Single(bench.Calls.All, "ask for rights");

        Assert.Null(await bench.Service.RepairAsync());

        Assert.Equal(["ask for rights", "repair"], bench.Calls.All[^4..^2]);
        Assert.Equal((false, false), (bench.Service.Current.CleanUpNeeded, bench.Service.Current.RepairNeeded));
    }

    /// <summary>A power cut: this program has not seen it, but the rules in the firewall are still there.</summary>
    [Fact]
    public async Task What_is_there_since_before_the_start_of_the_program_is_told_and_the_next_tunnel_takes_it_away()
    {
        await using var bench = new ConnectionBench();
        bench.Helper.HasLeft = true;
        await bench.Service.CleanUpAsync();
        Assert.Equal((true, true), (bench.Service.Current.CleanUpNeeded, bench.Service.Current.RepairNeeded));
        Assert.DoesNotContain("ask for rights", bench.Calls.All);

        await bench.ConnectedAsync();
        Assert.True(bench.Service.Current.RepairNeeded);
        Assert.Null(await bench.ApplyAsync(ConnectionBench.Whole));

        await bench.UntilAsync(shot => shot is { RepairNeeded: false, CleanUpNeeded: false });
        Assert.DoesNotContain("repair", bench.Calls.All);
    }

    /// <summary>A tunnel of ours has nothing to do with it, so its start does not take it away.</summary>
    [Fact]
    public async Task What_3_x_has_left_is_told_until_the_user_has_it_repaired()
    {
        await using var bench = new ConnectionBench();
        bench.Helper.HasOldVersionLeft = true;
        await bench.Service.CleanUpAsync();
        Assert.Equal((true, true, true), Left(bench.Service.Current));
        await bench.ConnectedAsync(ConnectionBench.Whole);
        Assert.Equal((true, true, true), Left(bench.Service.Current));
        await bench.DisconnectAsync();
        Assert.Equal((true, true, true), Left(bench.Service.Current));

        Assert.Null(await bench.Service.RepairAsync());

        Assert.Contains("repair, also OnionHop 3", bench.Calls.All);
        Assert.Equal((false, false, false), Left(bench.Service.Current));

        static (bool, bool, bool) Left(Snapshot now) => (now.CleanUpNeeded, now.RepairNeeded, now.HasOldVersionLeft);
    }

    [Fact]
    public async Task What_the_helper_could_not_put_back_is_told_also_while_it_goes_on()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(ConnectionBench.Whole);
        bench.Helper.Say(new HelperEvent.NotUndone("FirewallRules: The firewall is off."));

        Assert.IsType<ConnectionState.Connected>((await bench.UntilAsync(shot => shot is { RepairNeeded: true, CleanUpNeeded: true })).State);
        Assert.Contains("Not undone: FirewallRules: The firewall is off.", bench.Log);
    }

    /// <summary>The tunnel is one of the last things that still stand, and Repair would take it away.</summary>
    [Fact]
    public async Task Nothing_is_repaired_while_a_connection_stands()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(ConnectionBench.Whole);
        bench.Helper.Say(new HelperEvent.NotUndone("Dns"));
        await bench.UntilAsync(shot => shot.RepairNeeded);

        Assert.Equal(ReasonCode.NotUndone, (await bench.Service.RepairAsync())?.Code);

        Assert.DoesNotContain("repair", bench.Calls.All);
        Assert.IsType<ConnectionState.Connected>(bench.Service.Current.State);
    }

    [Theory]
    [InlineData(ReasonCode.AdminDeclined, true)]
    [InlineData(ReasonCode.NotUndone, false)]
    public async Task A_repair_that_does_not_work_says_why_and_the_button_stays(ReasonCode code, bool isAtQuestion)
    {
        await using var bench = new ConnectionBench();
        bench.Helper.HasLeft = true;
        if (isAtQuestion) bench.Helper.AnswerToPermission = new Reason(code);
        else bench.Helper.AnswerToRepair = new Reason(code);

        await bench.Service.CleanUpAsync();
        Assert.Equal(code, (await bench.Service.RepairAsync())?.Code);
        Assert.True(bench.Service.Current.CleanUpNeeded);

        (bench.Helper.AnswerToPermission, bench.Helper.AnswerToRepair) = (null, null);
        Assert.Null(await bench.Service.RepairAsync());
        Assert.False(bench.Service.Current.CleanUpNeeded);
    }

    /// <summary>Only the proxy is left, so nobody is asked for rights that nothing needs.</summary>
    [Fact]
    public async Task A_repair_of_the_proxy_alone_asks_for_no_rights()
    {
        await using var bench = new ConnectionBench();
        bench.Proxy.OnRestore = () => throw new IOException("no");
        await bench.ConnectedAsync();
        await bench.DisconnectAsync();
        Assert.Equal((true, false), (bench.Service.Current.CleanUpNeeded, bench.Service.Current.RepairNeeded));
        bench.Proxy.OnRestore = () => Task.CompletedTask;

        Assert.Null(await bench.Service.RepairAsync());

        Assert.False(bench.Service.Current.CleanUpNeeded);
        Assert.DoesNotContain("ask for rights", bench.Calls.All);
    }

    /// <summary>The helper has nothing to do with the proxy, so its good news says nothing about that one.</summary>
    [Fact]
    public async Task After_a_repair_of_the_tunnel_a_proxy_that_is_still_wrong_is_told()
    {
        await using var bench = new ConnectionBench();
        bench.Proxy.OnRestore = () => throw new IOException("no");
        await bench.ConnectedAsync(ConnectionBench.Whole);
        bench.Helper.Say(new HelperEvent.NotUndone("Dns"));
        await bench.DisconnectAsync();

        Assert.Equal(ReasonCode.NotUndone, (await bench.Service.RepairAsync())?.Code);
        Assert.Equal((true, false), (bench.Service.Current.CleanUpNeeded, bench.Service.Current.RepairNeeded));

        bench.Proxy.OnRestore = () => Task.CompletedTask;
        Assert.Null(await bench.Service.RepairAsync());
        Assert.False(bench.Service.Current.CleanUpNeeded);
    }

    /// <summary>The block of a helper that is gone locks the user out, and only a new helper can lift it.</summary>
    [Fact]
    public async Task The_button_that_lets_everything_out_takes_a_new_helper_if_the_old_one_is_gone()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(ConnectionBench.Blocked);
        bench.Helper.Lose(HasEnded);
        await bench.FailureAsync();
        Assert.True(bench.Service.Current.TrafficBlocked);

        Assert.Null(await bench.Service.ReleaseTrafficAsync());

        Assert.Contains("repair", bench.Calls.All);
        Assert.Equal(Snapshot.Off with { Version = bench.Service.Current.Version }, bench.Service.Current);
    }

    /// <summary>The computer is offline then, although nobody has ever told this program of a block (3.8.3).</summary>
    [Fact]
    public async Task The_block_of_a_helper_that_is_killed_before_it_can_say_so_is_found_all_the_same()
    {
        await using var bench = new ConnectionBench();
        bench.Helper.DiesBeforeItSpeaks = true;

        Assert.Equal(HasEnded, await bench.FailedAsync(ConnectionBench.Blocked));
        Assert.True(bench.Service.Current.TrafficBlocked);

        Assert.Null(await bench.Service.ReleaseTrafficAsync());
        Assert.Equal(Snapshot.Off with { Version = bench.Service.Current.Version }, bench.Service.Current);
    }

    /// <summary>A click on Repair in a window that is just closing. The end has done what it can without a question.</summary>
    [Fact]
    public async Task A_repair_after_the_end_is_only_called_off()
    {
        var bench = new ConnectionBench();
        bench.Helper.HasLeft = true;
        await bench.Service.CleanUpAsync();
        Assert.True(bench.Service.Current.RepairNeeded);
        await bench.DisposeAsync();

        Assert.Equal(ReasonCode.Canceled, (await bench.Service.RepairAsync())?.Code);
    }

    /// <summary>A click on Connect during the question for the rights: the last wish counts, and whoever waits gets an answer.</summary>
    [Fact]
    public async Task A_connect_during_a_repair_ends_it()
    {
        await using var bench = new ConnectionBench();
        bench.Helper.HasLeft = true;
        var asked = new TaskCompletionSource();
        bench.Helper.OnCall = async (_, cancel) =>
        {
            asked.TrySetResult();
            await ConnectionBench.HangAsync(cancel);
        };
        var repair = bench.Service.RepairAsync();
        await asked.Task.InTimeAsync();

        await bench.ConnectedAsync();

        Assert.Equal(ReasonCode.Canceled, (await repair.InTimeAsync())?.Code);
        Assert.True(bench.Service.Current.RepairNeeded);
    }
}
