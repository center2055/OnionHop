using System.Diagnostics;
using System.Runtime.Versioning;
using OnionHop.Core.Connecting;

namespace OnionHop.Tests.RealTor;

/// <summary>The block of the helper in the real filters of Windows, while something of OnionHop or of the block is taken away.</summary>
[SupportedOSPlatform("windows")]
public sealed class RealBlockTests : RealTunnelBench
{
    private const string OfBlock = "block ";

    /// <summary>Else nobody knew whether these tests would see anything if the block did not work.</summary>
    [Fact]
    public async Task Without_the_block_there_are_ways_past_the_tunnel_and_they_are_told_83()
    {
        using var old = await OpenOldConnectionAsync();
        await ConnectAsync(Whole with { Block = false });
        Assert.True(Service.Current.Notices.HasFlag(ConnectionNotices.OldConnections));
        await TieToAdapterAsync("without the block", isSeen: true);
        await SendOnAsync(old, "without the block", isSeen: true);

        FromNow(isInTor: false, "the tunnel program is killed without the block");
        Kill("sing-box");
        var killed = Stopwatch.GetTimestamp();
        await Connection.UntilAsync(shot => shot.Tunnel != TunnelCarrying.Yes, TimeToConnect);
        await CarriesAsync("without the block again", killed);
        Assert.True(Service.Current.Notices.HasFlag(ConnectionNotices.WereOutside));
        await DisconnectAsync();
    }

    /// <summary>Nothing of OnionHop runs any more then. The filters are in Windows, and only the user has them taken away (3.8.3).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_helper_is_killed_and_the_block_stays_until_the_user_restores_the_internet(bool onlySomeApps)
    {
        await ConnectAsync(onlySomeApps ? SomeApps : Whole);
        FromNow(isInTor: true, "the helper is killed");
        Kill("OnionHopHelper");
        await Assert.ThrowsAsync<InvalidOperationException>(() => Connection.UntilAsync(_ => false, TimeToConnect));

        var failure = Assert.IsType<ConnectionState.Failed>(Service.Current.State).Report.Main;
        Assert.Equal((ReasonCode.TunnelStopped, true, onlySomeApps), (failure.Code, Service.Current.TrafficBlocked, Service.Current.BlocksOnlyApps));
        Assert.Empty(Process.GetProcessesByName("tor"));
        Assert.Empty(Process.GetProcessesByName("sing-box"));
        Say($"left: {string.Join(", ", (await StateAsync()).Except(Before).Select(Hidden))}");
        await LeaveMarksAsync("a program in Tor after the end of the helper", TorCurl, isSeen: false);
        await TieToAdapterAsync("after the end of the helper", isSeen: false);
        await OpenAddressAsync("a program that belongs not into Tor after the end of the helper", DirectCurl, isSeen: onlySomeApps);

        FromNow(isInTor: false, "the user restores the internet");
        Assert.Null(await Service.ReleaseTrafficAsync());
        Assert.Equal((false, false, false), (Service.Current.HasBlock, Service.Current.CleanUpNeeded, Service.Current.RepairNeeded));
        await AsBeforeAsync();
        await OpenPageAsync(TorCurl, isTor: false);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_block_that_somebody_breaks_is_told_and_mended(bool onlySomeApps)
    {
        await ConnectAsync(onlySomeApps ? SomeApps : Whole);
        string[] whole = [.. (await StateAsync()).Where(line => line.StartsWith(OfBlock, StringComparison.Ordinal))];
        Say(string.Join(", ", whole));

        // Virtual machines are none of the chosen programs, so there is no route for them then.
        foreach (var part in onlySomeApps ? (string[])["everything else", "the sign"] : ["everything else", "a route", "the sign", "all filters"])
        {
            FromNow(isInTor: false, $"somebody takes a part of the block away: {part}");
            var (shown, began) = (Connection.Shown.Count(), Stopwatch.GetTimestamp());
            Say((await MachineAsync("damage", part)).Trim());
            await Connection.UntilAsync(_ => Connection.Shown.Skip(shown).Any(shot => shot.Notices.HasFlag(ConnectionNotices.BlockDamaged)), TimeToConnect);
            await Connection.UntilAsync(shot => shot.TrafficBlocked && shot.Notices.HasFlag(ConnectionNotices.BlockWasDamaged), TimeToConnect);
            Say($"told and mended after {Stopwatch.GetElapsedTime(began).TotalSeconds:0.0} s");
            Assert.Equal(whole, (await StateAsync()).Where(line => line.StartsWith(OfBlock, StringComparison.Ordinal)));
            FromNow(isInTor: true, "the block is whole again");
            await TieToAdapterAsync($"after it was mended: {part}", isSeen: false);
        }

        await OpenPageAsync(TorCurl, isTor: true);
        await DisconnectAsync();
    }

    /// <summary>
    /// The tunnel looks up which program a connection belongs to. Of one that has hung up by then it finds nothing, and what
    /// belongs to nobody goes out directly when only some apps use Tor.
    /// </summary>
    [Fact]
    public async Task A_chosen_program_that_hangs_up_at_once_does_not_get_past_Tor()
    {
        await ConnectAsync(SomeApps);
        foreach (var milliseconds in (int[])[0, 5, 50, 200]) await HangUpAsync("while the tunnel stands", milliseconds, seconds: 4);

        for (var round = 1; round <= 3; round++)
        {
            var hasty = HangUpAsync($"while the tunnel program is killed, round {round}", milliseconds: 100, seconds: 10);
            await Task.Delay(TimeSpan.FromSeconds(2), Cancel);
            FromNow(isInTor: true, "the tunnel program is killed while a program hangs up");
            Kill("sing-box");
            var killed = Stopwatch.GetTimestamp();
            await Connection.UntilAsync(shot => shot.Tunnel != TunnelCarrying.Yes, TimeToConnect);
            await CarriesAsync($"killed while a program hangs up, round {round}", killed);
            await hasty;

            // The helper starts it only three times a minute.
            await Task.Delay(TimeSpan.FromSeconds(20), Cancel);
        }

        await OpenPageAsync(TorCurl, isTor: true);
        await DisconnectAsync();
    }

    /// <summary>The addresses at home are on no list of others, so the packet leaves this machine and nobody answers.</summary>
    [Fact]
    public async Task The_home_network_is_open_but_not_for_names_and_closed_if_the_user_wants_that()
    {
        await ConnectAsync(Whole);
        await OpenAddressAsync("a device at home", TorCurl, isSeen: true, "192.168.77.{0}");
        await AskAtHomeAsync("open");

        await ChangeAsync(Whole with { AllowHomeNetwork = false }, "the home network is closed");
        await OpenAddressAsync("a device at home that is closed", TorCurl, isSeen: false, "192.168.77.{0}");
        await OpenAddressAsync("a device at home that is closed, by a program that is set to direct", DirectCurl, isSeen: false, "192.168.77.{0}");
        await AskAtHomeAsync("closed");
        await OpenPageAsync(TorCurl, isTor: true);
        await DisconnectAsync();
    }

    private async Task HangUpAsync(string when, int milliseconds, int seconds)
    {
        var address = Mark(Never, $"a chosen program that hangs up after {milliseconds} ms, {when}", number => $"192.0.2.{number}");
        Say($"{when}, after {milliseconds} ms: {(await ScriptAsync("tunnel-hasty.ps1", address, $"{milliseconds}", $"{seconds}")).Trim()}");
    }

    private static Task<(int Code, string Text)> OpenAddressAsync(string who, string program, bool isSeen, string address = "192.0.2.{0}") =>
        CurlAsync(program, $"http://{Mark(isSeen ? Must : Never, $"an address, {who}", number => string.Format(null, address, number))}/", "--max-time", "4");

    /// <summary>The router and whoever listens there must never see which sites are opened.</summary>
    private static Task<(int Code, string Text)> AskAtHomeAsync(string home) =>
        RunAsync(Path.Combine(Environment.SystemDirectory, "nslookup.exe"), "-timeout=2", "-retry=1", $"{Mark(Never, $"the name of a site, asked at a router, the home network is {home}")}.example.com", "192.168.77.1");
}
