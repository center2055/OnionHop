using OnionHop.Helper;
using OnionHop.Helper.Windows;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Helper;

/// <summary>What a helper finds that ended in the middle, and what stays when Windows refuses to undo something.</summary>
public sealed class CleanUpTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("Files\nTunnelProgram\nFirewallRules\nend")]
    // Half written, damaged and from another version. Each says that something stands, but not what.
    [InlineData("Files\nTunnelPro")]
    [InlineData("Files\nTunnelProgram")]
    [InlineData("")]
    [InlineData("\0\0\0\0\0\0\0\0")]
    [InlineData("Files\nSomethingNew\nend")]
    [InlineData("7\nend")]
    public async Task The_next_helper_undoes_what_the_last_one_has_left(string journal)
    {
        await using var lab = new HelperLab { Computer = { Adapter = true, Rules = true } };
        Directory.CreateDirectory(Path.Combine(lab.Data, "tunnel-1"));
        await File.WriteAllTextAsync(Path.Combine(lab.Data, "tunnel-1", "config.json"), "{}", Cancel);
        await File.WriteAllTextAsync(lab.Journal, journal, Cancel);

        var welcome = await lab.WelcomeAsync();

        // Behind the Welcome comes what belongs to the block.
        await lab.AskAsync(new HelperCommand.TorReady(false));
        Assert.True(welcome.Found.Tunnel);
        lab.NothingIsLeft();
    }

    [Fact]
    public async Task An_adapter_is_found_without_a_journal_too()
    {
        await using var lab = new HelperLab { Computer = { Adapter = true, Rules = true } };

        var welcome = await lab.WelcomeAsync();

        Assert.True(welcome.Found.Tunnel);
        lab.NothingIsLeft();
    }

    /// <summary>Whoever sees a broken network opens OnionHop and closes it again at once.</summary>
    [Fact]
    public async Task An_app_that_ends_in_the_middle_of_the_clean_up_does_not_stop_it()
    {
        await using var lab = new HelperLab { Computer = { Adapter = true, AdapterStays = true, Rules = true } };
        await lab.ConnectAsync();
        await lab.SendAsync(new HelperCommand.Hello(HelperConnection.Protocol));
        while (!lab.Computer.Calls.All.Contains("end programs")) await Task.Delay(5, Cancel);

        lab.App.Dispose();
        await Task.Delay(100, Cancel);
        lab.TimeRuns = true;
        await lab.WaitForEndAsync();

        Assert.False(lab.Computer.Rules);
    }

    [Fact]
    public async Task Repair_does_not_need_a_journal()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        lab.Computer.Rules = lab.Computer.Adapter = true;

        Assert.Equal([new HelperEvent.Done()], await lab.AskAsync(new HelperCommand.Repair(OfOldVersion: false)));

        lab.NothingIsLeft();
    }

    /// <summary>They belong to another program, which may still want them. So no helper removes them by itself.</summary>
    [Fact]
    public async Task What_3_x_has_left_goes_only_if_the_user_wants_it()
    {
        await using var lab = new HelperLab { Computer = { Adapter = true, Rules = true, RulesOf3x = true } };
        await lab.WelcomeAsync();
        await lab.AskAsync(new HelperCommand.Repair(OfOldVersion: false));
        Assert.True(lab.Computer.RulesOf3x);

        lab.Computer.FirewallWorks = false;
        var refused = await lab.AskAsync(new HelperCommand.Repair(OfOldVersion: true));
        Assert.Contains("Rules of OnionHop 3: The firewall is off.", Assert.IsType<HelperEvent.Failed>(refused[^1]).Detail, StringComparison.Ordinal);

        lab.Computer.FirewallWorks = true;
        Assert.Equal([new HelperEvent.Done()], await lab.AskAsync(new HelperCommand.Repair(OfOldVersion: true)));
        Assert.False(lab.Computer.RulesOf3x);
    }

    /// <summary>One change that Windows does not undo must not keep the others, and the next helper has to know of it.</summary>
    [Fact]
    public async Task What_cannot_be_undone_is_named_and_tried_again_by_the_next_helper()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.StartAsync();
        lab.Computer.FirewallWorks = false;

        var answer = await lab.AskAsync(new HelperCommand.StopTunnel(KeepBlock: false));

        Assert.Equal(new HelperEvent.Failed(HelperProblem.NotUndone, "FirewallRules: The firewall is off."), answer[^1]);
        Assert.False(lab.Computer.Adapter);
        Assert.Empty(lab.TunnelFolders);
        await lab.CloseAsync();
        Assert.True(lab.Computer.Rules);

        await using (var next = new HelperLab { Root = lab.Root, Computer = lab.Computer })
        {
            Assert.True((await next.WelcomeAsync()).Found.Tunnel);
            Assert.Equal(new HelperEvent.NotUndone("FirewallRules: The firewall is off."), await next.HearAsync());
        }

        lab.Computer.FirewallWorks = true;
        await using var last = new HelperLab { Root = lab.Root, Computer = lab.Computer };
        Assert.True((await last.WelcomeAsync()).Found.Tunnel);
        lab.NothingIsLeft();
    }

    /// <summary>.NET has more kinds of errors than the helper can know.</summary>
    [Fact]
    public async Task An_error_that_nobody_expects_does_not_keep_the_rest_from_being_undone()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.StartAsync("geoip-xx");
        lab.Computer.AdaptersCannotBeRead = true;

        var answer = await lab.AskAsync(new HelperCommand.StopTunnel(KeepBlock: false));

        Assert.Equal(HelperProblem.NotUndone, Assert.IsType<HelperEvent.Failed>(answer[^1]).Problem);
        Assert.False(lab.Computer.Rules);
        Assert.Empty(lab.TunnelFolders);
    }

    /// <summary>The rest does not wait for it for long, and the user hears of it.</summary>
    [Fact]
    public async Task An_adapter_that_stays_is_no_success()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.StartAsync();
        lab.Computer.AdapterStays = true;
        lab.TimeRuns = true;

        var answer = await lab.AskAsync(new HelperCommand.StopTunnel(KeepBlock: false));

        Assert.Equal(HelperProblem.NotUndone, Assert.IsType<HelperEvent.Failed>(answer[^1]).Problem);
        Assert.False(lab.Computer.Rules);
    }

    [Fact]
    public async Task Adapters_of_an_older_version_are_removed_at_every_start_of_a_helper()
    {
        await using var lab = new HelperLab();

        await lab.WelcomeAsync();

        Assert.Contains("remove old adapters", lab.Computer.Calls.All);
    }

    /// <summary>Other programs use the same driver, and a 3.x can be connected right now.</summary>
    [Fact]
    public void Only_adapters_that_3x_has_left_behind_are_removed()
    {
        KnownAdapter[] known =
        [
            new("OnionHop1a2b", @"SWD\Wintun\{1}"),
            new("OnionHop3c4d", @"SWD\WINTUN\{2}"),
            new("OnionHopffff", @"SWD\Wintun\{3}"),
            new("OnionHop", @"SWD\Wintun\{4}"),
            new("OnionHop Lab", @"SWD\Wintun\{5}"),
            new("OnionHop1a2b", @"PCI\VEN_8086\1"),
            new("Other VPN", @"SWD\Wintun\{6}"),
        ];

        Assert.Equal([@"SWD\Wintun\{1}", @"SWD\WINTUN\{2}"], OldAdapters.LeftBehind(known, ["Ethernet", "OnionHopffff"]));
    }

    [Fact]
    public void A_journal_says_what_it_was_told()
    {
        var file = Path.GetTempFileName();
        File.Delete(file);
        try
        {
            var journal = new Journal(file);
            Assert.True(journal.Add(Change.Files));
            Assert.False(journal.Add(Change.Files));
            Assert.True(journal.Add(Change.FirewallRules));

            Assert.Equal([Change.Files, Change.FirewallRules], new Journal(file).Changes);

            journal.Remove(Change.Files);
            Assert.Equal([Change.FirewallRules], new Journal(file).Changes);
            journal.Remove(Change.FirewallRules);
            Assert.False(File.Exists(file));
        }
        finally
        {
            File.Delete(file);
        }
    }
}
