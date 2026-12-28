using OnionHop.Cli;
using OnionHop.Core.Bridges;
using OnionHop.Core.Bridges.Supply;
using OnionHop.Core.Connecting;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;
using OnionHop.Core.Storage;
using OnionHop.Tests.Bridges;
using OnionHop.Tests.Bridges.Testing;
using OnionHop.Tests.Fakes;
using static OnionHop.Core.Contracts;

namespace OnionHop.Tests.Cli;

/// <summary>The test of bridges at the command line. The bridges are servers on this computer.</summary>
public sealed class ScanTests : IAsyncDisposable
{
    private const string SeenByProvider = "The test goes to the bridges without Tor. Your provider can see which servers this computer contacts, and may know some of them as bridges.\n";

    private readonly CliBench _bench = new();
    private readonly TestInternet _internet = new();
    private bool _isOnline = true;

    public ScanTests() => _bench.OnTest = proxy => _internet.Tester(proxy, _ => Task.FromResult(_isOnline));

    public async ValueTask DisposeAsync()
    {
        await _bench.DisposeAsync();
        await _internet.DisposeAsync();
    }

    /// <summary>Scripts of 3.13 read these fields.</summary>
    [Theory]
    [InlineData("scan custom --json")]
    [InlineData("scan CUSTOM json 50")]
    public async Task The_result_for_a_script_has_the_fields_of_3_13_and_nothing_else(string command)
    {
        await HaveAsync(Good(1), Good(2), Dead(3));
        Assert.Equal(ExitCodes.Success, await _bench.RunAsync(command.Split(' ')));
        Assert.Equal("""{"type":"custom","scanned":3,"reachable":2}""" + "\n", _bench.Output);
        Assert.Contains("2 of 3 bridges of your own answered", _bench.Errors, StringComparison.Ordinal);
    }

    [Fact]
    public async Task People_see_who_can_watch_how_it_goes_on_and_which_bridges_answer()
    {
        await HaveAsync([.. Enumerable.Range(1, 17).Select(Good), Dead(18)]);
        Assert.Equal(ExitCodes.Success, await _bench.RunAsync("scan", "custom"));
        Assert.Equal(
            SeenByProvider + "Testing 18 bridges of your own. Ctrl+C ends it.\n  10 of 18 tested, 10 answered\n  18 of 18 tested, 17 answered\n", _bench.Errors);
        var lines = _bench.Output.Split('\n');
        Assert.Equal("17 of 18 bridges of your own answered, the fastest first:", lines[0]);
        Assert.Equal(15, lines.Count(line => line.Contains(" ms  192.0.2.", StringComparison.Ordinal)));
        Assert.Equal(["  ... and 2 more.", ""], lines[^2..]);
    }

    /// <summary>The first line is there before the first bridge hears of this computer.</summary>
    [Fact]
    public async Task It_says_what_the_provider_can_see_before_anything_goes_out()
    {
        await HaveAsync(Good(1));
        var saidBefore = "";
        _bench.OnTest = proxy =>
        {
            saidBefore = _bench.Errors;
            return _internet.Tester(proxy);
        };
        await _bench.RunAsync("scan", "custom");
        Assert.StartsWith(SeenByProvider, saidBefore, StringComparison.Ordinal);
        Assert.Single(_internet.Contacted);
    }

    [Theory]
    [InlineData("obfs4", "obfs4", 3, Transport.Obfs4)]
    [InlineData("vanilla", "vanilla", 2, Transport.Plain)]
    [InlineData("meek", "meek-azure", 1, Transport.Meek)]
    [InlineData("automatic", "automatic", 4, Transport.Obfs4, Transport.WebTunnel, Transport.Snowflake, Transport.Meek)]
    public async Task Public_bridges_come_from_the_lists_that_are_here(string kind, string name, int count, params Transport[] kinds)
    {
        await _bench.RunAsync("scan", kind, $"{count}", "--json");
        Assert.Contains($"Testing {count} ", _bench.Errors, StringComparison.Ordinal);
        Assert.StartsWith($$"""{"type":"{{name}}",""", _bench.Output, StringComparison.Ordinal);

        await using var data = await OpenAsync();
        await using var supply = new BridgeSupply(data.PublicBridges, (_, _, _) => throw new NotSupportedException(), (_, _) => throw new NotSupportedException(), _bench.Time, new Random(1), _ => { });
        var chosen = ScanOrder.Read([kind, $"{count}"])!.Choose(supply, OwnBridges.Empty);
        Assert.Equal(count, chosen.Length);
        Assert.Equal(kinds, chosen.Select(line => line.Transport).Distinct());
    }

    [Fact]
    public async Task No_list_is_loaded_past_Tor_for_a_test()
    {
        var pages = 0;
        _bench.OnAsk = (_, _) => throw new InvalidOperationException($"Page {++pages}");
        await _bench.RunAsync("scan", "obfs4", "5");
        Assert.Equal(0, pages);
        Assert.Equal(5, _internet.Contacted.Count);
    }

    /// <summary>3.13 takes the words behind the kind in any order.</summary>
    [Theory]
    [InlineData("obfs4", "obfs4 200 False False")]
    [InlineData("obfs4 150 --use", "obfs4 150 True False")]
    [InlineData("OBFS4 use 5", "obfs4 5 True False")]
    [InlineData("meek-azure 0", "meek 1 False False")]
    [InlineData("vanilla -7", "plain 1 False False")]
    [InlineData("auto 5000 --json", "automatic 1000 False True")]
    [InlineData("", null)]
    [InlineData("--use", null)]
    [InlineData("obfs5", null)]
    [InlineData("obfs4 --uze", null)]
    public void The_words_of_3_13_are_taken_and_a_mistake_is_one(string words, string? expected)
    {
        var order = ScanOrder.Read(Command.Split(words));
        Assert.Equal(expected, order is null ? null : $"{order.Kind} {order.Most} {order.IsToUse} {order.IsJson}");
    }

    [Fact]
    public async Task A_mistake_ends_with_2()
    {
        Assert.Equal(ExitCodes.WrongUsage, await _bench.RunAsync("scan"));
        Assert.Equal("Usage: scan <kind|custom> [count] [--use] [--json]\n", _bench.Errors);
    }

    [Theory]
    [InlineData("conjure")]
    [InlineData("dnstt")]
    public async Task A_kind_that_is_gone_says_so(string kind)
    {
        Assert.Equal(ExitCodes.Failure, await _bench.RunAsync("scan", kind));
        Assert.Equal($"OnionHop 4 does not use {kind} bridges, so there is nothing to test.\n", _bench.Errors);
    }

    [Fact]
    public async Task What_became_of_the_own_bridges_is_kept()
    {
        await HaveAsync(Good(1), Dead(2));
        await _bench.RunAsync("scan", "custom");
        await using var data = await OpenAsync();
        Assert.Equal([true, false], data.Bridges.Current.All.Select(bridge => bridge.Test?.Worked));
        Assert.Equal(BridgeUse.Automatic, data.Settings.Current.Get(SettingsRegistry.Bridges));
    }

    /// <summary>Without internet every bridge is silent. Whoever sees that later would throw good bridges away.</summary>
    [Theory]
    [InlineData(true, "There is a network, but nothing gets out of it.")]
    [InlineData(false, "This computer is in no network.")]
    public async Task Without_internet_nothing_is_kept_and_it_ends_with_1(bool hasNetwork, string words)
    {
        _bench.HasNetwork = hasNetwork;
        _isOnline = false;
        await HaveAsync(Dead(1), Dead(2));
        Assert.Equal(ExitCodes.Failure, await _bench.RunAsync("scan", "custom"));
        Assert.Equal(ExitCodes.Failure, await _bench.RunAsync("scan", "custom", "--use"));
        Assert.Contains(words, _bench.Errors, StringComparison.Ordinal);
        await using var data = await OpenAsync();
        Assert.All(data.Bridges.Current.All, bridge => Assert.True(bridge is { Test: null, IsOn: true }));
        Assert.Equal(BridgeUse.Automatic, data.Settings.Current.Get(SettingsRegistry.Bridges));
    }

    /// <summary>In 3.x this replaced the own bridges without a question.</summary>
    [Fact]
    public async Task Use_takes_those_that_answer_and_only_switches_the_others_off()
    {
        await HaveAsync(Good(1), Dead(2));
        Assert.Equal(ExitCodes.Success, await _bench.RunAsync("scan", "custom", "--use"));
        Assert.Contains("From now on connect uses only the bridges that answered (1).", _bench.Output, StringComparison.Ordinal);
        await using (var data = await OpenAsync())
        {
            Assert.Equal([Good(1), Dead(2)], data.Bridges.Current.All.Select(bridge => bridge.Text));
            Assert.Equal([true, false], data.Bridges.Current.All.Select(bridge => bridge.IsOn));
            Assert.Equal(BridgeUse.Own, data.Settings.Current.Get(SettingsRegistry.Bridges));
        }

        var answered = new[] { Sample.Line(Sample.Obfs4(7)), Sample.Line(Dead(2)) };
        var own = ScanOrder.OnlyThese(answered, OwnBridges.Empty.Add([new OwnBridge(Good(1)), new OwnBridge(Dead(2), IsOn: false, "Aunt")]));
        Assert.Equal([(Good(1), false, ""), (Dead(2), true, "Aunt"), (Sample.Obfs4(7), true, "")], own.All.Select(bridge => (bridge.Text, bridge.IsOn, bridge.Name)));
    }

    [Fact]
    public async Task If_nobody_answers_the_choice_of_bridges_stays()
    {
        await HaveAsync(Dead(1));
        Assert.Equal(ExitCodes.Failure, await _bench.RunAsync("scan", "custom", "--use"));
        Assert.Equal("None of 1 bridges of your own answered. This network may block them.\n", _bench.Output);
        await using var data = await OpenAsync();
        Assert.True(Assert.Single(data.Bridges.Current.All).IsOn);
        Assert.Equal(BridgeUse.Automatic, data.Settings.Current.Get(SettingsRegistry.Bridges));
    }

    [Fact]
    public async Task If_the_result_cannot_be_saved_it_says_so_and_ends_with_1()
    {
        await HaveAsync(Good(1));
        _bench.OnTest = proxy =>
        {
            var file = Path.Combine(_bench.Folder, SettingsFiles.Bridges);
            File.Delete(file);
            Directory.CreateDirectory(Path.Combine(file, "in the way"));
            return _internet.Tester(proxy);
        };
        Assert.Equal(ExitCodes.Failure, await _bench.RunAsync("scan", "custom"));
        Assert.EndsWith("What was found could not be saved.\n", _bench.Errors, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_own_bridges_there_is_nothing_to_test()
    {
        Assert.Equal(ExitCodes.Failure, await _bench.RunAsync("scan", "custom"));
        Assert.Equal("There are no bridges of your own that could be tested.\n", _bench.Errors);
    }

    /// <summary>The bridge says nothing and the clock stands still, so only the wish of the user can end it.</summary>
    [Fact]
    public async Task Ctrl_C_ends_it_at_once_with_130()
    {
        await HaveAsync(Good(1));
        _internet.SilentForProgram.Add("192.0.2.1");
        var run = _bench.StartAsync("scan", "custom");
        await _bench.UntilAsync(() => !_internet.Contacted.IsEmpty, "a contact");
        _bench.Stop();
        Assert.Equal(ExitCodes.Stopped, await run.InTimeAsync());
        await using var data = await OpenAsync();
        Assert.Null(Assert.Single(data.Bridges.Current.All).Test);
    }

    /// <summary>The bridge program of the test would get into the way of the one that is just being tried.</summary>
    [Fact]
    public async Task While_a_connection_is_made_again_it_waits()
    {
        await HaveAsync(Good(1));
        using var reader = new SilentReader("connect");
        _bench.Input = reader;
        var run = _bench.StartAsync();
        await reader.Asked.InTimeAsync();
        var gate = new TaskCompletionSource();
        _bench.Engine.OnStart = _ => gate.Task;
        _bench.Engine.Session.Exit(ReasonCode.EngineStopped);
        await _bench.SeesAsync("The connection was lost");

        reader.Type("scan custom");
        await _bench.SeesAsync("a test would disturb it");
        Assert.Empty(_internet.Contacted);
        _bench.Stop();
        gate.SetResult();
        await run.InTimeAsync();
    }

    [Fact]
    public async Task The_proxy_of_the_user_is_never_left_out()
    {
        await HaveAsync(Good(1));
        await File.WriteAllTextAsync(Path.Combine(_bench.Folder, SettingsFiles.Preferences), """{"upstreamProxy.type":"socks5","upstreamProxy.address":"proxy.example:1080"}""", TestContext.Current.CancellationToken);
        UpstreamProxy? used = null;
        _bench.OnTest = proxy =>
        {
            used = proxy;
            return _internet.Tester();
        };
        await _bench.RunAsync("scan", "custom");
        Assert.Equal("proxy.example", used?.Host);
        Assert.StartsWith("The test goes to the bridges without Tor, through your proxy.", _bench.Errors, StringComparison.Ordinal);
    }

    /// <summary>The address in a WebTunnel line is made up, and the path of its website is the key to the bridge.</summary>
    [Fact]
    public async Task Of_a_bridge_behind_a_website_only_the_name_is_shown()
    {
        _internet.Site("site1.example", "198.51.100.1", Servers.Website("site1.example", Servers.Switching));
        _internet.Site("a1.example", "198.51.100.2", Servers.Website("a1.example", "HTTP/1.1 200 OK\r\n\r\n"));
        await HaveAsync(Sample.WebTunnel(1), Sample.Snowflake(1));
        await _bench.RunAsync("scan", "custom");
        Assert.Equal(["a1.example,b1.example", "site1.example"], _bench.Output.Split('\n')[1..3].Select(line => line.Split(" ms  ")[1]).Order());
    }

    /// <summary>One that makes the handshake, and one that refuses it.</summary>
    private string Good(int number)
    {
        _internet.GoodForProgram.Add($"192.0.2.{number}");
        return Sample.Obfs4(number);
    }

    private static string Dead(int number) => Sample.Obfs4(number);

    private async Task HaveAsync(params string[] lines)
    {
        await using var data = await OpenAsync();
        data.Bridges.Update(own => own.Add(lines.Select(line => new OwnBridge(line))));
    }

    private Task<UserData> OpenAsync() => UserData.OpenAsync(_bench.Folder, SystemKind.Linux, new FakeSecretProtection(), TimeProvider.System, _ => { });
}
