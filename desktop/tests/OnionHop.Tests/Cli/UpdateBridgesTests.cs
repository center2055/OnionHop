using System.Collections.Concurrent;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Net;
using OnionHop.Tests.Bridges.Supply;
using static OnionHop.Core.Contracts;

namespace OnionHop.Tests.Cli;

/// <summary>The click on "Load new lists" of the command line: which way it takes, and what it asks for.</summary>
public sealed class UpdateBridgesTests : IAsyncDisposable
{
    private readonly CliBench _bench = new();

    /// <summary>Which way each question took, and to which page.</summary>
    private readonly ConcurrentQueue<(WebWay Way, string Page)> _asked = new();

    public UpdateBridgesTests() => _bench.OnAsk = (way, question) =>
    {
        _asked.Enqueue((way, question.Address.AbsoluteUri));
        return Task.FromResult(new WebAnswer(question.Address.AbsoluteUri == SupplyBench.Map ? OnionHop.Tests.Bridges.Data.Read("circumvention-map.json") : ListText.Of(Transport.Obfs4, 60), null));
    };

    public ValueTask DisposeAsync() => _bench.DisposeAsync();

    /// <summary>The provider sees it only where there is no other way, and then somebody has asked for it.</summary>
    [Fact]
    public async Task New_lists_come_through_Tor_if_there_is_a_connection()
    {
        Assert.Equal(ExitCodes.Success, await _bench.RunAsync("update-bridges"));
        Assert.Equal("There is no connection here, so your provider can see that lists of bridges are loaded.\n", _bench.Errors);
        Assert.NotEmpty(_asked);
        Assert.All(_asked, asked => Assert.IsType<WebWay.Direct>(asked.Way));
        _asked.Clear();

        await using var other = new CliBench { OnAsk = _bench.OnAsk };
        await other.TypeAsync("connect", "update-bridges");
        Assert.Empty(other.Errors);
        Assert.NotEmpty(_asked);
        Assert.All(_asked, asked => Assert.Equal(WebWay.ThroughTor.ForLists(9050), asked.Way));
    }

    [Fact]
    public async Task New_lists_are_there_for_the_next_connect()
    {
        Assert.Equal(ExitCodes.Success, await _bench.RunAsync("update-bridges"));
        Assert.Equal("New lists of bridges are here. The next connect uses them.\n", _bench.Output);
        Assert.True(File.Exists(Path.Combine(_bench.Folder, SettingsFiles.PublicBridges)));
    }

    [Fact]
    public async Task If_no_list_comes_it_ends_with_1()
    {
        _bench.OnAsk = (_, _) => throw new WebFailure("Nobody is there");
        Assert.Equal(ExitCodes.Failure, await _bench.RunAsync("update-bridges"));
        Assert.EndsWith("No list of bridges came. What was there before still counts.\n", _bench.Errors, StringComparison.Ordinal);
    }

    /// <summary>Who has just lost Tor for a moment has not asked to be seen by the provider.</summary>
    [Fact]
    public async Task While_the_connection_is_made_again_nothing_is_loaded_past_Tor()
    {
        using var reader = new SilentReader("connect");
        _bench.Input = reader;
        var run = _bench.StartAsync();
        await reader.Asked.InTimeAsync();
        var gate = new TaskCompletionSource();
        _bench.Engine.OnStart = _ => gate.Task;
        _bench.Engine.Session.Exit(ReasonCode.EngineStopped);
        await _bench.SeesAsync("The connection was lost");

        reader.Type("update-bridges");
        await _bench.SeesAsync("nothing is loaded past Tor meanwhile");
        Assert.Empty(_asked);
        _bench.Stop();
        gate.SetResult();
        await run.InTimeAsync();
    }

    /// <summary>Lists are what helps when a connect is not possible, so nothing that only a connect needs may be in the way.</summary>
    [Fact]
    public async Task Settings_that_stop_a_connect_do_not_stop_new_lists()
    {
        await SaveAsync("""{"sharing.lan":"on","sharing.interface":"gone0"}""");
        Assert.Equal(ExitCodes.Failure, await _bench.RunAsync("connect"));
        Assert.Equal(ExitCodes.Success, await _bench.RunAsync("update-bridges"));
    }

    [Fact]
    public async Task Without_a_connection_the_lists_come_through_the_proxy_of_the_user()
    {
        await SaveAsync("""{"upstreamProxy.type":"socks5","upstreamProxy.address":"proxy.example:1080"}""");
        Assert.Equal(ExitCodes.Success, await _bench.RunAsync("update-bridges"));
        Assert.All(_asked, asked => Assert.Equal("proxy.example", Assert.IsType<WebWay.ThroughProxy>(asked.Way).Proxy.Host));
    }

    [Fact]
    public async Task A_proxy_without_an_address_is_never_left_out()
    {
        await SaveAsync("""{"upstreamProxy.type":"socks5"}""");
        Assert.Equal(ExitCodes.Failure, await _bench.RunAsync("update-bridges"));
        Assert.Empty(_asked);
    }

    /// <summary>
    /// Else the daily renewal would not ask for them either, because all looks new, and the next connect in this country
    /// would have only bridges that everybody has.
    /// </summary>
    [Fact]
    public async Task Tor_is_asked_for_bridges_of_the_country_that_a_connect_guesses()
    {
        var memory = _bench.Connection.Memory;
        memory.Save(memory.Load().WithCountry("IR", _bench.Time.GetUtcNow()));
        await _bench.TypeAsync("connect", "update-bridges");
        Assert.Contains(_asked, asked => asked.Page == SupplyBench.Settings);
    }

    private Task SaveAsync(string preferences) =>
        File.WriteAllTextAsync(Path.Combine(_bench.Folder, SettingsFiles.Preferences), preferences, TestContext.Current.CancellationToken);
}
