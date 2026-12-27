using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using OnionHop.Core;
using OnionHop.Core.Bridges.Supply;
using OnionHop.Core.Bridges.Testing;
using OnionHop.Core.Connecting;
using OnionHop.Core.Engines;
using OnionHop.Core.Net;
using OnionHop.Core.Runtime;
using OnionHop.Core.Storage;
using OnionHop.Tests.Engines;
using OnionHop.Tests.Fakes;
using OnionHop.Tests.FakeTorTests;
using OnionHop.Tests.Net;

namespace OnionHop.Tests.Bridges.Testing;

/// <summary>The program itself is a copy of FakeTor here. What it says to the bridges is tested on the machines of GitHub.</summary>
public sealed class BridgeProgramTests : IAsyncDisposable
{
    private readonly string _folder = EngineBench.NewFolder();
    private readonly ConcurrentQueue<string> _log = new();

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync() => await EngineBench.DeleteAsync(_folder);

    [Fact]
    public async Task It_starts_with_all_kinds_and_ends_when_nobody_needs_it()
    {
        var tied = 0;
        var parts = Parts(process =>
        {
            tied = process.Id;
            return new Nothing();
        });
        var program = await BridgeProgram.StartAsync(parts, null, Cancel).InTimeAsync();
        Assert.Equal(1, EngineBench.Running(_folder));
        Assert.NotEqual(0, tied);

        await program.DisposeAsync().AsTask().InTimeAsync();
        Assert.Equal(0, EngineBench.Running(_folder));
    }

    /// <summary>FakeTor refuses a login that is not escaped, as lyrebird does.</summary>
    [Theory]
    [InlineData(UpstreamProxyKind.Https, "192.0.2.1")]
    [InlineData(UpstreamProxyKind.Socks5, "2001:db8::1")]
    public async Task The_proxy_of_the_user_can_have_any_password_88(UpstreamProxyKind kind, string host)
    {
        await using var program = await BridgeProgram.StartAsync(Parts(), new UpstreamProxy(kind, host, 1080, "jane doe", "a@b/c:d%#?ä"), Cancel).InTimeAsync();
    }

    /// <summary>With the wrong name of the language it would talk to the proxy in a way that this one does not understand.</summary>
    [Theory]
    [InlineData(UpstreamProxyKind.Https, null, "http://192.0.2.1:1080")]
    [InlineData(UpstreamProxyKind.Socks5, "jane", "socks5://jane:@192.0.2.1:1080")]
    public void The_program_hears_which_kind_of_proxy_it_is_88(UpstreamProxyKind kind, string? user, string expected) =>
        Assert.Equal(expected, TransportPrograms.StartWithoutTor(new EngineFolders(_folder), Systems.Current, ["obfs4"], new UpstreamProxy(kind, "192.0.2.1", 1080, user, null)).Environment["TOR_PT_PROXY"]);

    /// <summary>Tor takes the name and looks it up itself. The program does not start with one.</summary>
    [Fact]
    public async Task The_proxy_of_the_user_can_have_a_name_88()
    {
        await using var program = await BridgeProgram.StartAsync(Parts(), new UpstreamProxy(UpstreamProxyKind.Socks5, "localhost", 1080, null, null), Cancel).InTimeAsync();
    }

    [Fact]
    public async Task A_proxy_that_is_not_found_is_named_and_not_the_program_88()
    {
        var proxy = new UpstreamProxy(UpstreamProxyKind.Socks5, "a..b", 1080, null, null);
        var error = await Assert.ThrowsAsync<ReasonException>(() => BridgeProgram.StartAsync(Parts(), proxy, Cancel).InTimeAsync());
        Assert.Equal(ReasonCode.UpstreamProxyFailed, error.Reason.Code);
        Assert.Equal(0, EngineBench.Running(_folder));
    }

    [Fact]
    public async Task The_login_is_not_in_the_log_when_the_program_refuses_the_proxy_81()
    {
        // The program does not understand the part behind the percent sign.
        var proxy = new UpstreamProxy(UpstreamProxyKind.Https, "fe80::1%5", 1080, "jane", "secret");
        var error = await Assert.ThrowsAsync<ReasonException>(() => BridgeProgram.StartAsync(Parts(), proxy, Cancel).InTimeAsync());
        Assert.Equal(new Reason(ReasonCode.TransportDidNotStart, "PROXY-ERROR failed to parse proxy config: invalid userinfo"), error.Reason);
        Assert.DoesNotContain(_log, line => line.Contains("secret", StringComparison.Ordinal) || line.Contains("jane", StringComparison.Ordinal));
        Assert.Equal(0, EngineBench.Running(_folder));
    }

    /// <summary>A program that is not ready is of no use, and one that listens for the whole network at home must not be used.</summary>
    [Theory]
    [InlineData("", "It is not ready in time")]
    [InlineData("CMETHOD obfs4 socks5 127.0.0.1:1", "It is not ready in time")]
    [InlineData("CMETHOD obfs4 socks5 127.0.0.1:1\nEND", "It ended with 0")]
    [InlineData("CMETHODS DONE", "It has no port")]
    [InlineData("CMETHOD obfs4 socks5 192.0.2.1:1\nCMETHODS DONE", "It has no port")]
    [InlineData("CMETHOD-ERROR obfs4 not for jane:secret\nCMETHODS DONE", "CMETHOD-ERROR obfs4 not for [hidden]:[hidden]")]
    [InlineData($"CMETHOD-ERROR obfs4 192.0.2.7:443 {Sample.Fingerprint}\nCMETHODS DONE", "CMETHOD-ERROR obfs4 [ip] [relay]")]
    public async Task A_program_that_does_not_get_ready_is_ended_and_named_74(string words, string why)
    {
        var time = new FastClock();
        var parts = Parts(time: time);
        var state = Directory.CreateDirectory(Path.Combine(parts.Folders.Data, "pt_state"));
        var script = Path.Combine(state.FullName, "faketransport.txt");
        await File.WriteAllTextAsync(script, words, Cancel);
        var start = BridgeProgram.StartAsync(parts, new UpstreamProxy(UpstreamProxyKind.Https, "192.0.2.1", 1080, "jane", "secret"), Cancel);
        if (why.Contains("time", StringComparison.Ordinal))
        {
            // It takes them away when it has said them.
            await Patience.UntilAsync(() => !File.Exists(script));
            Assert.False(start.IsCompleted);
            time.Advance(TimeSpan.FromSeconds(10));
        }

        var error = await Assert.ThrowsAsync<ReasonException>(() => start.InTimeAsync());
        Assert.Equal(new Reason(ReasonCode.TransportDidNotStart, why), error.Reason);
        Assert.Equal(0, EngineBench.Running(_folder));
    }

    [Fact]
    public async Task A_program_that_is_gone_is_named_74()
    {
        var parts = Parts();
        File.Delete(TransportPrograms.FullPath(parts.Folders, Systems.Current));
        var error = await Assert.ThrowsAsync<ReasonException>(() => BridgeProgram.StartAsync(parts, null, Cancel).InTimeAsync());
        Assert.Equal(ReasonCode.TransportDidNotStart, error.Reason.Code);
    }

    [Fact]
    public async Task A_cancelled_start_leaves_no_program_behind()
    {
        var parts = Parts();
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => BridgeProgram.StartAsync(parts, null, stop.Token).InTimeAsync());
        Assert.Equal(0, EngineBench.Running(_folder));
    }

    /// <summary>With long names as they are in real lines. lyrebird splits at ';' and takes the backslash off again.</summary>
    [Theory]
    [InlineData(3)]
    [InlineData(255)]
    [InlineData(256)]
    [InlineData(510)]
    public void Settings_fill_the_name_first_and_then_the_password(int bytes)
    {
        var login = BridgeProgram.LoginOf([new("a", new string('x', bytes - 2))]);
        Assert.Equal(Math.Min(255, bytes), login.User.Length);
        Assert.Equal(Math.Max(1, bytes - 255), login.Password.Length);
        if (bytes <= 255) Assert.Equal([0], login.Password.ToArray());
    }

    [Fact]
    public void Signs_with_a_meaning_are_escaped_as_Tor_does_it() =>
        Assert.Equal(@"url=https://a.example/?x\;y;ver=0\\1", Encoding.UTF8.GetString(BridgeProgram.LoginOf([new("url", "https://a.example/?x;y"), new("ver", @"0\1")]).User.Span));

    [Fact]
    public async Task Behind_the_fronts_every_address_ends_at_the_same_service()
    {
        List<string> requests = [];
        await using var service = TlsSite.Page("service.example", "hello", requests);
        await using var socks = new FakeSocks(_ => service.EndPoint);
        await using var program = new BridgeProgram(new Dictionary<string, int> { ["meek_lite"] = socks.Port }, process: null);

        var way = program.WayBehind("https://front.example|a.example+b.example");
        var answer = await new RouteClient(TimeProvider.System, TlsSite.Trusted).AskAsync(way, new WebQuestion(new Uri("https://service.example/moat")), Cancel);

        Assert.Equal("hello", answer.Text);
        Assert.StartsWith("GET /moat HTTP/1.1\r\nHost: service.example\r\n", Assert.Single(requests));
        Assert.Equal("targets=https://front.example|a.example+b.example", Assert.Single(socks.Questions).Settings);

        // The front could read along if the certificate were not checked behind it.
        await Assert.ThrowsAsync<WebFailure>(() => new RouteClient(TimeProvider.System, TlsSite.Trusted).AskAsync(way, new WebQuestion(new Uri("https://other.example/")), Cancel));
    }

    [Fact]
    public async Task A_kind_that_the_program_does_not_have_is_no_bridge()
    {
        await using var program = new BridgeProgram(new Dictionary<string, int>(), process: null);
        await Assert.ThrowsAsync<IOException>(() => program.ConnectAsync(Sample.Line(Sample.Obfs4()), Cancel));
    }

    /// <summary>Hanging up without a word is about the bridge only as long as the program itself is still there.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_program_that_has_ended_is_no_silent_bridge_74(bool isStillThere)
    {
        await using var service = isStillThere ? new LocalService((_, _) => Task.CompletedTask) : await LocalService.StoppedAsync();
        await using var program = new BridgeProgram(new Dictionary<string, int> { ["obfs4"] = service.EndPoint.Port }, process: null);
        var connection = program.ConnectAsync(Sample.Line(Sample.Obfs4()), Cancel);
        if (isStillThere) await Assert.ThrowsAnyAsync<IOException>(() => connection);
        else Assert.Equal(ReasonCode.TransportDidNotStart, (await Assert.ThrowsAsync<ReasonException>(() => connection)).Reason.Code);
    }

    /// <summary>
    /// With the real parts, and before the first connect, which else puts the program into its folder. It ends at once here, so
    /// the question ends on this computer.
    /// </summary>
    [Fact]
    public async Task After_a_question_to_Tor_no_program_is_left_74()
    {
        await using var data = await UserData.OpenAsync(Path.Combine(_folder, "settings"), SystemKind.Linux, new FakeSecretProtection(), TimeProvider.System, _log.Enqueue);
        var (package, programs) = (Path.Combine(_folder, "package"), Path.Combine(_folder, "programs"));
        EngineBench.CopyFakeTor(Path.Combine(package, "tor", "pluggable_transports"), "lyrebird");
        await using var supply = new BridgeSupply(QuietComputer.Of(package, programs, _log.Enqueue) with { Time = new FastClock() }, data);
        var answer = Assert.IsType<TorsAnswer.NoAnswer>(await supply.AskTorAsync(new WebWay.Direct(), "IR", Cancel).InTimeAsync());
        Assert.Equal((ReasonCode.TransportDidNotStart, "It has ended in the middle"), (answer.Why?.Code, answer.Why?.Detail));
        Assert.Equal(0, EngineBench.Running(_folder));

        // The first connect gets the same folder again, so nothing holds it any more.
        using var place = await new RuntimeFiles(package, programs, TimeProvider.System, _log.Enqueue).PrepareAsync(Cancel);
        Assert.Equal(Contracts.Folders.TorData, place.Folders.DataName);
    }

    /// <summary>A connect would take the program for one that a crash has left behind, and end it.</summary>
    [Fact]
    public async Task The_folder_is_held_until_the_program_is_gone_74()
    {
        var wasRunning = -1;
        var program = await BridgeProgram.StartAsync(Parts(), null, Cancel).InTimeAsync();
        program.Holding(new Ending(() => wasRunning = EngineBench.Running(_folder)));
        await program.DisposeAsync().AsTask().InTimeAsync();
        Assert.Equal(0, wasRunning);
    }

    /// <summary>With the real parts too. The program starts for the obfs4 bridge, which then turns out to be nobody's.</summary>
    [Fact]
    public async Task After_a_test_no_program_is_left_74()
    {
        var starts = 0;
        var tester = new BridgeTester(Parts(_ =>
        {
            starts++;
            return new Nothing();
        }), null);
        var report = await tester.TestAsync([Sample.Line(Sample.Obfs4())], TestLimits.EveryOne, null, Cancel).InTimeAsync();
        Assert.Equal((TestAnswer.NotAsked, 1), (Assert.Single(report.Bridges).Answer, starts));
        Assert.Equal(0, EngineBench.Running(_folder));
    }

    /// <summary>Their time stands still. So a computer that is slow does not look like a program that is, and nothing is killed.</summary>
    private EngineParts Parts(Func<Process, IDisposable>? tieToUs = null, FastClock? time = null)
    {
        var folders = new EngineFolders(_folder);
        Directory.CreateDirectory(folders.Data);
        EngineBench.CopyFakeTor(Path.Combine(folders.Tor, "pluggable_transports"), "lyrebird");
        Assert.True(File.Exists(TransportPrograms.FullPath(folders, Systems.Current)));
        return new EngineParts(folders, tieToUs, time ?? new FastClock(), _log.Enqueue);
    }

    private sealed class Ending(Action end) : IDisposable
    {
        public void Dispose() => end();
    }

    private sealed class Nothing : IDisposable
    {
        public void Dispose()
        {
        }
    }
}
