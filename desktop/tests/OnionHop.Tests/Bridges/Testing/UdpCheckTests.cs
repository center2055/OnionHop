using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using OnionHop.Core.Bridges;
using OnionHop.Core.Bridges.Testing;
using OnionHop.Core.Connecting;
using OnionHop.Tests.FakeTorTests;

namespace OnionHop.Tests.Bridges.Testing;

/// <summary>Against a server on this computer.</summary>
public sealed class UdpCheckTests : IDisposable
{
    private readonly FastClock _time = new();
    private readonly CancellationTokenSource _over = new();
    private readonly Socket _server = new(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
    private readonly ConcurrentQueue<byte[]> _questions = new();

    public UdpCheckTests() => _server.Bind(new IPEndPoint(IPAddress.Loopback, 0));

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private string Server => $"stun:127.0.0.1:{((IPEndPoint)_server.LocalEndPoint!).Port}";

    private UdpCheck Check => new(_ => true, _time);

    public void Dispose()
    {
        _over.Cancel();
        _server.Dispose();
        _over.Dispose();
    }

    [Fact]
    public async Task One_server_that_answers_is_enough()
    {
        _ = AnswerAsync(question => [1, 1, 0, 0, .. question.AsSpan(4, 16)]);
        Assert.True(await Check.AnybodyAnswersAsync(["damaged::", "stun:127.0.0.1:1", Server], Cancel).InTimeAsync());
        Assert.True(_questions.TryPeek(out var question));
        Assert.Equal([0, 1, 0, 0, 0x21, 0x12, 0xA4, 0x42], question[..8]);
        Assert.Equal(20, question.Length);
    }

    /// <summary>A packet can get lost on the way, so it is sent again after a second.</summary>
    [Fact]
    public async Task A_lost_packet_is_no_silence()
    {
        _ = AnswerAsync(question => _questions.Count < 2 ? null : [1, 1, 0, 0, .. question.AsSpan(4, 16)]);
        Assert.True(await _time.RunUntilAsync(Check.AnybodyAnswersAsync([Server], Cancel), secondsPerStep: 1));
        Assert.True(_questions.Count >= 2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Silence_and_the_answer_to_another_question_do_not_count(bool answersWrong)
    {
        _ = AnswerAsync(_ => answersWrong ? [1, 1, 0, 0, 0x21, 0x12, 0xA4, 0x42, .. new byte[12]] : null);
        var check = Check.AnybodyAnswersAsync([Server], Cancel);
        await Patience.UntilAsync(() => !_questions.IsEmpty);
        Assert.False(await _time.RunUntilAsync(check, secondsPerStep: 1));
        Assert.True(_time.Passed <= TimeSpan.FromSeconds(5), $"It took {_time.Passed}.");
    }

    /// <summary>A hostile line must not make this computer ask around at home.</summary>
    [Fact]
    public async Task Nobody_at_home_is_asked()
    {
        Assert.False(await new UdpCheck(PublicInternet.Holds, _time).AnybodyAnswersAsync([Server, "stun:192.168.1.1:3478", "stun:localhost:3478"], Cancel).InTimeAsync());
        Assert.Equal(0, _server.Available);
    }

    /// <summary>A pasted line with a thousand servers would have this computer send packets to all of them.</summary>
    [Fact]
    public async Task No_more_than_eight_are_asked()
    {
        var check = Check.AnybodyAnswersAsync([.. Enumerable.Range(1, 8).Select(_ => "stun:127.0.0.1:1"), Server], Cancel);
        await _time.RunUntilAsync(check, secondsPerStep: 1);
        Assert.Equal(0, _server.Available);
    }

    /// <summary>The question would go past the proxy, and whoever has one wants nothing to do that.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Behind_a_proxy_nobody_is_asked(bool hasProxy)
    {
        var proxy = hasProxy ? new UpstreamProxy(UpstreamProxyKind.Socks5, "127.0.0.1", 1, null, null) : null;
        var parts = TestParts.Of(proxy, _ => throw new NotSupportedException(), _time);
        Assert.Equal(hasProxy, await parts.UdpGetsOut([Server], Cancel).InTimeAsync());
    }

    [Fact]
    public async Task The_user_can_stop_it()
    {
        using var stop = new CancellationTokenSource();
        var check = Check.AnybodyAnswersAsync([Server], stop.Token);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => check.InTimeAsync());
    }

    /// <param name="answer">Null: it says nothing.</param>
    private async Task AnswerAsync(Func<byte[], byte[]?> answer)
    {
        var buffer = new byte[100];
        while (!_over.IsCancellationRequested)
        {
            var got = await _server.ReceiveFromAsync(buffer, new IPEndPoint(IPAddress.Any, 0), _over.Token);
            var question = buffer[..got.ReceivedBytes];
            _questions.Enqueue(question);
            if (answer(question) is { } said) await _server.SendToAsync(said, got.RemoteEndPoint, _over.Token);
        }
    }
}
