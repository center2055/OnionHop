using System.Diagnostics;
using System.Net;
using System.Runtime.Versioning;
using OnionHop.Core.Connecting;
using OnionHop.Tunnel;

namespace OnionHop.Tests.RealTor;

/// <summary>The whole computer and some apps through the real Tor network. The block stands from before Tor starts until the end.</summary>
[SupportedOSPlatform("windows")]
public sealed class RealTunnelTests : RealTunnelBench
{
    [Fact]
    public async Task The_whole_computer_goes_through_Tor_but_for_the_program_that_is_set_to_direct()
    {
        using var old = await OpenOldConnectionAsync();
        await ConnectAsync(Whole);
        Assert.Equal(ConnectionNotices.None, Service.Current.Notices & (ConnectionNotices.OldConnections | ConnectionNotices.WereOutside));
        var first = await OpenPageAsync(TorCurl, isTor: true);
        await OpenPageAsync(DirectCurl, isTor: false);
        await LeaveMarksAsync("a program in Tor", TorCurl, isSeen: false);
        await LeaveMarksAsync("a program set to direct", DirectCurl, isSeen: true);
        await TieToAdapterAsync("whole computer", isSeen: false);
        await SendOnAsync(old, "whole computer", isSeen: false);

        FromNow(isInTor: true, "New Identity");
        Assert.IsType<NewRouteResult.Taken>(await Service.NewRouteAsync());
        var second = await OpenPageAsync(TorCurl, isTor: true);
        Say($"after New Identity it comes out {(first.Equals(second) ? "at the same exit" : "elsewhere")}");

        // As after a change from Wi-Fi to a phone. The old server may be out of reach from here.
        FromNow(isInTor: true, "the network gets another server for names");
        await MachineAsync("other names");
        try
        {
            await OpenPageAsync(DirectCurl, isTor: false);
            await LeaveMarksAsync("a direct program after the change of the server for names", DirectCurl, isSeen: true);
            await LeaveMarksAsync("a program in Tor after that change", TorCurl, isSeen: false);
            await OpenPageAsync(TorCurl, isTor: true);
        }
        finally
        {
            await MachineAsync("old names");
        }

        await DisconnectAsync();
        await OpenPageAsync(TorCurl, isTor: false);
    }

    [Fact]
    public async Task Some_apps_and_then_the_whole_computer_and_a_site_that_goes_out_directly()
    {
        await ConnectAsync(SomeApps);
        await OpenPageAsync(TorCurl, isTor: true);
        await OpenPageAsync(DirectCurl, isTor: false);
        await LeaveMarksAsync("the chosen program", TorCurl, isSeen: false);
        await LeaveMarksAsync("a program that is not chosen", DirectCurl, isSeen: true);
        await TieToAdapterAsync("the chosen program", isSeen: false);

        var tor = Assert.Single(Process.GetProcessesByName("tor")).Id;
        await ChangeAsync(Whole with { Sites = [new SiteRule(SiteKind.Domain, "example.org", TrafficPath.Direct)] }, "a new plan");
        Assert.False(Service.Current.Notices.HasFlag(ConnectionNotices.WereOutside));
        Assert.Equal(tor, Assert.Single(Process.GetProcessesByName("tor")).Id);
        await OpenPageAsync(TorCurl, isTor: true);
        var site = Mark(Must, "a site set to direct, asked by a program in Tor");
        await CurlAsync(TorCurl, $"https://{site}.example.org/");
        await LeaveMarksAsync("the same program at other sites", TorCurl, isSeen: false);

        await DisconnectAsync();
    }

    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 1)]
    public async Task The_tunnel_program_is_killed_and_comes_back_with_the_same_Tor(bool onlySomeApps, int rounds)
    {
        await ConnectAsync(onlySomeApps ? SomeApps : Whole);
        var tor = Assert.Single(Process.GetProcessesByName("tor")).Id;
        for (var round = 1; round <= rounds; round++)
        {
            var old = (await Dns.GetHostAddressesAsync(Page.Host, Cancel))[0];
            FromNow(isInTor: true, $"the tunnel program is killed, round {round}");
            Kill("sing-box");
            var killed = Stopwatch.GetTimestamp();
            await Connection.UntilAsync(shot => shot.Tunnel != TunnelCarrying.Yes, TimeToConnect);
            await CarriesAsync($"tunnel program killed, round {round}", killed);
            Assert.Equal(tor, Assert.Single(Process.GetProcessesByName("tor")).Id);
            Assert.False(Service.Current.Notices.HasFlag(ConnectionNotices.WereOutside));
            await OpenPageAsync(TorCurl, isTor: true);

            // A browser remembers it for longer than the system. The new program must not take it for another site.
            if (!onlySomeApps)
            {
                var (code, _) = await CurlAsync(TorCurl, $"https://{old}/", "--insecure", "--max-time", "10");
                Say($"an address from before leads nowhere now: {code}");
                Assert.NotEqual(0, code);
            }

            // The helper starts it only three times a minute.
            await Task.Delay(TimeSpan.FromSeconds(25), Cancel);
        }

        await DisconnectAsync();
    }

    /// <summary>Tor gets nothing out for as long as it is pushed, so only the last step helps, a new one.</summary>
    [Fact]
    public async Task A_Tor_that_does_not_come_back_after_three_pushes_is_replaced_and_the_tunnel_stays()
    {
        await ConnectAsync(Whole);
        using var tor = Assert.Single(Process.GetProcessesByName("tor"));
        await MachineAsync("hold", tor.MainModule!.FileName);
        FromNow(isInTor: true, "the tunnel program is killed and Tor gets nothing out");
        Kill("sing-box");
        var killed = Stopwatch.GetTimestamp();
        await Connection.UntilAsync(shot => shot.State is ConnectionState.Reconnecting, TimeToConnect);
        Say($"given up after {Stopwatch.GetElapsedTime(killed).TotalSeconds:0} s");
        Assert.True(tor.WaitForExit(TimeSpan.FromSeconds(15)));
        Assert.Single(Process.GetProcessesByName("sing-box"));
        FromNow(isInTor: true, "the tunnel is back and Tor is replaced");
        await LeaveMarksAsync("a program in Tor while there is none", TorCurl, isSeen: false);

        await MachineAsync("let go");
        await CarriesAsync("a new Tor", killed);
        await OpenPageAsync(TorCurl, isTor: true);
        await DisconnectAsync();
    }

    [Fact]
    public async Task Tor_is_killed_and_nothing_goes_past_it_until_the_next_one_is_there()
    {
        // With such a rule the tunnel asks for the names of all sites through Tor.
        await ConnectAsync(Whole with { Sites = [new SiteRule(SiteKind.AddressRange, "203.0.113.0/24", TrafficPath.Blocked)] });
        using var tor = Assert.Single(Process.GetProcessesByName("tor"));
        await MachineAsync("hold", tor.MainModule!.FileName);
        FromNow(isInTor: true, "Tor is killed");
        tor.Kill();
        await Connection.UntilAsync(shot => shot.State is ConnectionState.Reconnecting, TimeToConnect);
        Assert.Single(Process.GetProcessesByName("sing-box"));
        await LeaveMarksAsync("a program in Tor after its end", TorCurl, isSeen: false);
        Say($"a question for A meanwhile: {await AskForNameAsync("A")}");
        var refused = await AskForNameAsync("TXT");
        Say($"a question for TXT meanwhile: {refused}");
        Assert.Contains("Server failed", refused, StringComparison.OrdinalIgnoreCase);
        await OpenPageAsync(DirectCurl, isTor: false);

        var held = Stopwatch.GetTimestamp();
        await MachineAsync("let go");
        await CarriesAsync("the next Tor", held);
        await OpenPageAsync(TorCurl, isTor: true);
        foreach (var type in (string[])["A", "TXT", "MX"]) Say($"the same question with Tor: {await AskForNameAsync(type)}");
        await DisconnectAsync();
    }
}
