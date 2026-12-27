using System.Net;
using Avalonia.Headless.XUnit;
using OnionHop.App.Home;
using OnionHop.App.Tests.Look;
using OnionHop.App.Tests.Shell;
using OnionHop.App.Tests.Start;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;
using OnionHop.Tests;

namespace OnionHop.App.Tests.Home;

/// <summary>The card with the address, in the whole app.</summary>
public sealed class HomeAddressTests
{
    /// <summary>3.13: nothing on this page sends anything by itself. Off, the own address would tell a server that somebody is here.</summary>
    [AvaloniaFact]
    public async Task Nobody_is_asked_for_the_address_before_a_click()
    {
        await using var bench = await OpenAsync(Stage.Settings().With(SettingsRegistry.UpdateNotice, false));
        foreach (var state in new[] { Snapshots.Preparing, Snapshots.Connecting, Snapshots.Checking, Homes.Connected(), Snapshots.Reconnecting, Snapshots.Failed, Snapshots.Off })
        {
            bench.Tell(state);
            bench.Time.Advance(TimeSpan.FromMinutes(1));
            bench.Settle();
        }

        Assert.Empty(bench.Outside.Asked);
        Assert.DoesNotContain("look again", bench.Connection.Calls);
    }

    [AvaloniaFact]
    public async Task The_own_address_comes_from_a_server_and_that_of_the_exit_from_the_connection()
    {
        await using var bench = await OpenAsync();
        bench.Outside.Answer = _ => "192.0.2.200";
        await bench.Home.ToggleAddressCommand.ExecuteAsync(null);
        Assert.Equal(("192.0.2.200", "Your own address"), (bench.Home.Ui.Address.Shown, bench.Home.Ui.Address.Hint));
        Assert.Equal(["https://api.ipify.org/"], bench.Outside.Asked);

        bench.Tell(Homes.Connected());
        Assert.Null(bench.Home.Ui.Address.Shown);
        await bench.Home.ToggleAddressCommand.ExecuteAsync(null);
        Assert.Equal(("192.0.2.44", "Address of the exit"), (bench.Home.Ui.Address.Shown, bench.Home.Ui.Address.Hint));

        await bench.Home.ToggleAddressCommand.ExecuteAsync(null);
        Assert.True(bench.Home.Ui.Address.IsHidden);

        Assert.Single(bench.Outside.Asked);
        Assert.DoesNotContain("look again", bench.Connection.Calls);
    }

    /// <summary>The connection knows which way out is the one of Tor. A second question from the window could take another one.</summary>
    [AvaloniaFact]
    public async Task Whoever_wants_a_fresh_address_of_the_exit_asks_the_connection()
    {
        await using var bench = await OpenAsync();
        bench.Tell(Homes.Connected());

        await PressAsync(bench, HomeAction.LookUpAddress);
        Assert.Equal((1, 0), (bench.Connection.Calls.Count(call => call == "look again"), bench.Outside.Asked.Count));

        bench.Tell(WithExit(null));
        Assert.Equal(("Looking it up", false), (bench.Home.Ui.Address.Text, bench.Home.Ui.Address.CanAsk));
        Assert.False(bench.Home.Ui.Buttons.Single(button => button.Action == HomeAction.LookUpAddress).CanPress);
        bench.Tell(WithExit("192.0.2.45"));
        Assert.Equal("192.0.2.45", bench.Home.Ui.Address.Shown);
    }

    /// <summary>Tor still has its exit, but the programs come out at the own address or nowhere.</summary>
    [AvaloniaFact]
    public async Task While_the_tunnel_is_away_the_address_of_the_exit_is_nobodys()
    {
        await using var bench = await OpenAsync();
        var stands = Homes.Connected(new Coverage.WholeComputer([]));
        bench.Tell(stands);
        await bench.Home.ToggleAddressCommand.ExecuteAsync(null);

        bench.Tell(stands with { Tunnel = TunnelCarrying.No });
        Assert.Equal(("Waiting for Tor", null, false), (bench.Home.Ui.Address.Text, bench.Home.Ui.Address.Shown, bench.Home.Ui.Address.CanAsk));
        Assert.False(bench.Home.Ui.Buttons.Single(button => button.Action == HomeAction.LookUpAddress).CanPress);

        // Whoever had opened it does not have to do it again.
        bench.Tell(stands);
        Assert.Equal("192.0.2.44", bench.Home.Ui.Address.Shown);
    }

    [AvaloniaFact]
    public async Task An_answer_that_comes_after_a_change_is_forgotten()
    {
        await using var bench = await OpenAsync();
        var thinking = new TaskCompletionSource();
        (bench.Outside.Thinking, bench.Outside.Answer) = (thinking.Task, _ => "192.0.2.200");
        var asking = PressAsync(bench, HomeAction.LookUpAddress);
        Assert.Equal("Looking it up", bench.Home.Ui.Address.Text);

        bench.Tell(Homes.Connected());
        thinking.SetResult();
        await asking.InTimeAsync();
        bench.Settle();

        Assert.True(bench.Home.Ui.Address.IsHidden);
        await bench.Home.ToggleAddressCommand.ExecuteAsync(null);
        Assert.Equal("192.0.2.44", bench.Home.Ui.Address.Shown);
    }

    /// <summary>Tor takes another exit every few minutes, and also on a wish. The old address would be a wrong one from then on.</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_address_goes_with_its_exit_and_the_next_one_comes_without_a_question(bool isWish)
    {
        await using var bench = await OpenAsync();
        bench.Tell(Homes.Connected());
        await bench.Home.ToggleAddressCommand.ExecuteAsync(null);
        Assert.Equal("192.0.2.44", bench.Home.Ui.Address.Shown);

        if (isWish) await PressAsync(bench, HomeAction.NewIdentity);
        bench.Tell(WithExit(null) with { Route = RouteInfo.Unknown });
        Assert.Equal((null, "Looking it up"), (bench.Home.Ui.Address.Shown, bench.Home.Ui.Address.Text));

        bench.Tell(WithExit("192.0.2.46"));
        Assert.Equal(("192.0.2.46", "Address of the exit"), (bench.Home.Ui.Address.Shown, bench.Home.Ui.Address.Hint));
        Assert.Empty(bench.Outside.Asked);
    }

    /// <summary>Another connection can come out in another country. Nobody has asked to see that one yet.</summary>
    [AvaloniaFact]
    public async Task The_next_connection_hides_its_address_again()
    {
        await using var bench = await OpenAsync();
        bench.Tell(Homes.Connected());
        await bench.Home.ToggleAddressCommand.ExecuteAsync(null);

        bench.Tell(Snapshots.Reconnecting);
        bench.Tell(Homes.Connected());

        Assert.True(bench.Home.Ui.Address.IsHidden);
    }

    /// <summary>With a proxy of the user a server sees that one, and to go past it would show what it is there to hide.</summary>
    [AvaloniaTheory]
    [InlineData("proxy.example", "192.0.2.200", null)]
    [InlineData(null, null, "Address not known")]
    public async Task Behind_a_proxy_the_address_is_that_of_the_proxy(string? host, string? shown, string? text)
    {
        var settings = Stage.Settings().With(SettingsRegistry.UpstreamType, UpstreamProxyType.Socks5);
        await using var bench = await OpenAsync(host is null ? settings : settings.With(SettingsRegistry.UpstreamAddress, new ProxyAddress(host, 1080)));
        bench.Outside.Answer = _ => "192.0.2.200";
        Assert.Equal("Of your proxy. Click to look it up.", bench.Home.Ui.Address.Hint);

        await bench.Home.ToggleAddressCommand.ExecuteAsync(null);

        Assert.Equal((shown, text), (bench.Home.Ui.Address.Shown, bench.Home.Ui.Address.Text));
        Assert.Equal(host is null ? [] : ["through proxy.example https://api.ipify.org/"], bench.Outside.Asked);
        if (host is not null) Assert.Equal("Address of your proxy", bench.Home.Ui.Address.Hint);
    }

    private static Snapshot WithExit(string? address) => Homes.Connected() with
    {
        State = new ConnectionState.Connected(Homes.Noon, Homes.Snowflake, address is null ? null : new ExitInfo(IPAddress.Parse(address), "AT")),
    };

    private static async Task PressAsync(AppBench bench, HomeAction action) => await bench.Home.DoCommand.ExecuteAsync(new HomeButton(action, "word"));

    private static async Task<AppBench> OpenAsync(AppSettings? settings = null)
    {
        var bench = await AppBench.OpenAsync(settings);
        await bench.App.OpenAsync(isInTray: false);
        bench.Settle();
        return bench;
    }
}
