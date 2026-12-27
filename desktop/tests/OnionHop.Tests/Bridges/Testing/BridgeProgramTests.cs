using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using OnionHop.Core.Bridges.Testing;
using OnionHop.Core.Connecting;
using OnionHop.Core.Engines;
using OnionHop.Core.Net;
using OnionHop.Core.Runtime;
using OnionHop.Tests.Engines;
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
        var program = await BridgeProgram.StartAsync(parts, null, Cancel);
        Assert.Equal(1, EngineBench.Running(_folder));
        Assert.NotEqual(0, tied);

        var began = Stopwatch.GetTimestamp();
        await program.DisposeAsync();
        Assert.Equal(0, EngineBench.Running(_folder));

        // It ended by itself when its input was closed, and was not killed after a wait.
        Assert.True(Stopwatch.GetElapsedTime(began) < TimeSpan.FromSeconds(0.9));
    }

    /// <summary>FakeTor refuses a login that is not escaped, as lyrebird does.</summary>
    [Theory]
    [InlineData(UpstreamProxyKind.Https, "192.0.2.1")]
    [InlineData(UpstreamProxyKind.Socks5, "2001:db8::1")]
    public async Task The_proxy_of_the_user_can_have_any_password_88(UpstreamProxyKind kind, string host)
    {
        await using var program = await BridgeProgram.StartAsync(Parts(), new UpstreamProxy(kind, host, 1080, "jane doe", "a@b/c:d%#?ä"), Cancel);
    }

    /// <summary>Tor takes the name and looks it up itself. The program does not start with one.</summary>
    [Fact]
    public async Task The_proxy_of_the_user_can_have_a_name_88()
    {
        await using var program = await BridgeProgram.StartAsync(Parts(), new UpstreamProxy(UpstreamProxyKind.Socks5, "localhost", 1080, null, null), Cancel);
    }

    [Fact]
    public async Task A_proxy_that_is_not_found_is_named_and_not_the_program_88()
    {
        var proxy = new UpstreamProxy(UpstreamProxyKind.Socks5, "a..b", 1080, null, null);
        var error = await Assert.ThrowsAsync<ReasonException>(() => BridgeProgram.StartAsync(Parts(), proxy, Cancel));
        Assert.Equal(ReasonCode.UpstreamProxyFailed, error.Reason.Code);
        Assert.Equal(0, EngineBench.Running(_folder));
    }

    [Fact]
    public async Task The_login_is_not_in_the_log_when_the_program_refuses_the_proxy_81()
    {
        // The program does not understand the part behind the percent sign.
        var proxy = new UpstreamProxy(UpstreamProxyKind.Https, "fe80::1%5", 1080, "jane", "secret");
        var error = await Assert.ThrowsAsync<ReasonException>(() => BridgeProgram.StartAsync(Parts(), proxy, Cancel));
        Assert.Equal(new Reason(ReasonCode.TransportDidNotStart, "PROXY-ERROR failed to parse proxy config: invalid userinfo"), error.Reason);
        Assert.DoesNotContain(_log, line => line.Contains("secret", StringComparison.Ordinal) || line.Contains("jane", StringComparison.Ordinal));
        Assert.Equal(0, EngineBench.Running(_folder));
    }

    [Fact]
    public async Task A_program_that_is_gone_is_named_74()
    {
        var parts = Parts();
        File.Delete(TransportPrograms.FullPath(parts.Folders, Systems.Current));
        var error = await Assert.ThrowsAsync<ReasonException>(() => BridgeProgram.StartAsync(parts, null, Cancel));
        Assert.Equal(ReasonCode.TransportDidNotStart, error.Reason.Code);
    }

    [Fact]
    public async Task A_cancelled_start_leaves_no_program_behind()
    {
        var parts = Parts();
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => BridgeProgram.StartAsync(parts, null, stop.Token));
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

    private EngineParts Parts(Func<Process, IDisposable>? tieToUs = null)
    {
        var folders = new EngineFolders(_folder);
        Directory.CreateDirectory(folders.Data);
        EngineBench.CopyFakeTor(Path.Combine(folders.Tor, "pluggable_transports"), "lyrebird");
        Assert.True(File.Exists(TransportPrograms.FullPath(folders, Systems.Current)));
        return new EngineParts(folders, tieToUs, TimeProvider.System, _log.Enqueue);
    }

    private sealed class Nothing : IDisposable
    {
        public void Dispose()
        {
        }
    }
}
