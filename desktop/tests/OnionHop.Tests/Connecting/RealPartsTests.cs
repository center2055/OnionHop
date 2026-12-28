using System.Collections.Concurrent;
using System.Net;
using FakeTor.Scripts;
using Microsoft.Extensions.Time.Testing;
using OnionHop.Core.Bridges.Supply;
using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Core.Log;
using OnionHop.Core.Net;
using OnionHop.Core.Planning;
using OnionHop.Core.Relays;
using OnionHop.Core.Runtime;
using OnionHop.Core.Storage;
using OnionHop.Tests.Engines;
using OnionHop.Tests.Fakes;
using OnionHop.Tests.FakeTorTests;
using OnionHop.Tests.Helper;
using OnionHop.Tests.Net;
using OnionHop.Tests.Planning;

namespace OnionHop.Tests.Connecting;

/// <summary>What the computer and the user say arrives in the connection of the app. One wrong word in the list of the parts loses it.</summary>
public sealed class RealPartsTests : IAsyncLifetime
{
    private readonly string _folder = EngineBench.NewFolder();
    private readonly FakeTimeProvider _time = new();
    private UserData _data = null!;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private ComputerParts Computer => QuietComputer.Of("no package", Path.Combine(_folder, "programs"), _ => { }) with { Time = _time };

    public async ValueTask InitializeAsync() =>
        _data = await UserData.OpenAsync(Path.Combine(_folder, "settings"), Systems.Current, new FakeSecretProtection(), TimeProvider.System, _ => { });

    public async ValueTask DisposeAsync()
    {
        await _data.DisposeAsync();
        await EngineBench.DeleteAsync(_folder);
    }

    /// <summary>Both would fight for the proxy of the system and for the ports.</summary>
    [Fact]
    public async Task Next_to_an_old_version_nothing_is_even_put_into_its_folder()
    {
        await using var service = new ConnectionService(Of(Computer with { IsOldVersionOpen = () => true }));
        await service.ConnectAsync(ConnectionBench.Request);
        await Patience.UntilAsync(() => service.Current.State is ConnectionState.Failed);
        Assert.Equal(ReasonCode.OldVersionRunning, ((ConnectionState.Failed)service.Current.State).Report.Main.Code);
        Assert.False(Directory.Exists(Computer.Programs));
    }

    /// <summary>Nobody is asked, so these two are all there is before the user names a country (3.9).</summary>
    [Theory]
    [InlineData("Asia/Tehran", "en-US", "IR")]
    [InlineData("Europe/Berlin", "fa-IR", "IR")]
    [InlineData("Europe/Berlin", "de-DE", "DE")]
    public async Task The_country_is_guessed_from_the_clock_and_the_languages_of_the_computer(string zone, string language, string country)
    {
        _time.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone(zone, TimeSpan.Zero, null, null));
        await using var service = new ConnectionService(Of(Computer with { Languages = [language] }));
        Assert.Equal(country, service.CountryOf(null));
        Assert.Equal("NL", service.CountryOf("NL"));
    }

    /// <summary>A proxy at a port where somebody listens may be the Tor of the user, and is not taken for one that 3.x has left.</summary>
    [Fact]
    public void Whether_somebody_listens_at_a_port_is_asked_of_the_computer()
    {
        var parts = Of(Computer with { IsListening = port => port == 9051 });
        Assert.Equal((true, false), (parts.IsListening(9051), parts.IsListening(9052)));
    }

    /// <summary>The engine would wait for ever for a relay that does not exist.</summary>
    [Theory]
    [InlineData(TorEngineKind.Classic)]
    [InlineData(TorEngineKind.ArtiHop)]
    public async Task Both_engines_know_the_countries_without_an_exit(TorEngineKind kind)
    {
        var folders = new EngineFolders(Computer.Programs);
        foreach (var (folder, name) in new[] { (folders.Tor, "tor"), (folders.ArtiHop, "artihop") }) EngineBench.CopyFakeTor(folder, name);
        var start = Starts.Direct() with { Route = new RouteChoice(null, new RelayPin.Country("aq")) };

        var refused = await Assert.ThrowsAsync<ReasonException>(() => Of(Computer).CreateEngine(kind, folders).StartAsync(start, Cancel));
        Assert.Equal(ReasonCode.CountryHasNoExit, refused.Reason.Code);
    }

    /// <summary>The page offers it because Tor has told it, and the list in this program is older.</summary>
    [Fact]
    public async Task A_country_that_got_its_first_exit_after_the_build_can_be_chosen()
    {
        var folders = await FakeTorAsync();
        _data.Relays.Update(_ => new RelayList(_time.GetUtcNow(), [new Relay(new string('A', 40), "one", "AQ", 1000, CanBeExit: true, CanBeFirst: false)]));

        await using var session = await Of(Computer).CreateEngine(TorEngineKind.Classic, folders)
            .StartAsync(Starts.Direct(FakeTorLab.FreePort()) with { Route = new RouteChoice(null, new RelayPin.Country("aq")) }, Cancel);
        Assert.False(session.Exited.IsCompleted);
    }

    [Fact]
    public void The_tunnel_knows_whether_somebody_wants_to_see_everything()
    {
        using var detail = new LogDetail(_time);
        Assert.Same(detail, Of(Computer with { Detail = detail }).Tunnel.Detail);
    }

    /// <summary>Only the helper knows of the tunnel, and only the engine hears what Tor says.</summary>
    [Fact]
    public async Task Tor_warns_of_programs_that_only_know_an_address_unless_there_is_a_tunnel()
    {
        const string warning = "Your application (using socks5 to port 443) is giving Tor only an IP address.";
        var log = new ConcurrentQueue<string>();
        await using var helper = new FakeTunnelHost(new CallLog());
        var folders = await FakeTorAsync(new LogLine(LogLevel.Warn, warning), new LogLine(LogLevel.Warn, "the end"));

        Assert.True(await IsWarnedAsync());
        await helper.StartAsync(HelperLab.Plan(), block: false, Cancel);
        Assert.False(await IsWarnedAsync());

        async Task<bool> IsWarnedAsync()
        {
            log.Clear();
            await using var session = await Of(Computer with { Log = log.Enqueue }, helper).CreateEngine(TorEngineKind.Classic, folders).StartAsync(Starts.Direct(FakeTorLab.FreePort()), Cancel);
            await Patience.UntilAsync(() => log.Any(line => line.Contains("the end", StringComparison.Ordinal)));
            return log.Any(line => line.Contains(warning, StringComparison.Ordinal));
        }
    }

    /// <summary>The tunnel on macOS comes in step 21, and the block with it.</summary>
    [Fact]
    public async Task What_the_tunnel_cannot_do_yet_is_refused_before_anything_starts()
    {
        await using var service = new ConnectionService(Of(Computer));
        ReasonCode? expected = OperatingSystem.IsMacOS() ? ReasonCode.NotInThisVersion : null;
        Assert.Equal((expected, expected), (service.WhyNot(ConnectionBench.Blocked)?.Code, service.WhyNot(ConnectionBench.Whole)?.Code));
        Assert.Null(service.WhyNot(ConnectionBench.Request));
    }

    /// <summary>The network would see directly which bridges are asked, and behind such a proxy none of them would answer (#88).</summary>
    [Fact]
    public async Task The_bridges_are_tested_through_the_proxy_of_the_user()
    {
        await using var proxy = new FakeSocks(_ => (IPEndPoint?)null, method: 0);
        var input = PlanningSamples.Input("RU", PlanningSamples.Automatic with { Policy = BridgePolicy.OnlyKind, Kind = OnionHop.Core.Bridges.Transport.WebTunnel });
        input = input with { Request = input.Request with { UpstreamProxy = new UpstreamProxy(UpstreamProxyKind.Socks5, "127.0.0.1", proxy.Port, null, null) } };
        var order = new BridgeTestOrder(AttemptPlanner.Plan(input, new Random(1)), input, new EngineFolders(Computer.Programs));

        var result = await Of(Computer).Bridges.Test(order, Cancel).WaitAsync(Patience.Limit, Cancel);
        Assert.Empty(result.Answered);
        Assert.NotEmpty(proxy.Questions);
        Assert.All(proxy.Questions, question => Assert.EndsWith(".example", question.Host, StringComparison.Ordinal));
    }

    private async Task<EngineFolders> FakeTorAsync(params ScriptStep[] steps)
    {
        var folders = new EngineFolders(Computer.Programs);
        Directory.CreateDirectory(folders.Data);
        EngineBench.CopyFakeTor(folders.Tor, "tor");
        await File.WriteAllTextAsync(Path.Combine(folders.Tor, "geoip"), "", Cancel);
        await File.WriteAllTextAsync(Path.Combine(folders.Tor, "geoip6"), "", Cancel);
        await File.WriteAllTextAsync(Path.Combine(folders.Data, "faketor.json"), new TorScript().Then(steps).ToJson(), Cancel);
        return folders;
    }

    private ConnectionParts Of(ComputerParts computer, FakeTunnelHost? helper = null) =>
        RealParts.Of(computer, _data, new BridgeSupply(computer, _data), helper ?? new FakeTunnelHost(new CallLog()), new RouteClient(_time));
}
