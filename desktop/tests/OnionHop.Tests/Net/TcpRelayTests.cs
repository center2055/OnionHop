using System.IO.Pipelines;
using System.Net;
using System.Net.Sockets;
using OnionHop.Core.Net;
using OnionHop.Tests.FakeTorTests;

namespace OnionHop.Tests.Net;

/// <summary>The ends of a connection that cannot be brought about through a whole FakeTor.</summary>
public sealed class TcpRelayTests
{
    /// <summary>Tor ends one direction at once and the other a moment later. What is still under way must arrive (#89).</summary>
    [Fact]
    public async Task The_answer_still_comes_when_nothing_can_be_sent_any_more()
    {
        var (program, client) = await PairAsync();
        var (tor, toTor) = await PairAsync();
        using var ends = new Ends(program, tor);
        await using var way = new OneWay(toTor);
        await using var clientStream = new NetworkStream(client, ownsSocket: true);
        var relay = new TcpRelay(clientStream, PipeReader.Create(clientStream), way, new FastClock());
        var running = relay.RunAsync(relay.SendAllAsync, TestContext.Current.CancellationToken);

        await program.SendAsync("question"u8.ToArray(), TestContext.Current.CancellationToken);
        await way.Refused.Task.WaitAsync(FakeTorLab.Patience, TestContext.Current.CancellationToken);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        await tor.SendAsync("answer"u8.ToArray(), TestContext.Current.CancellationToken);
        tor.Shutdown(SocketShutdown.Both);

        await running.WaitAsync(FakeTorLab.Patience, TestContext.Current.CancellationToken);
        client.Shutdown(SocketShutdown.Send);
        Assert.Equal("answer".Length, await program.ReceiveAsync(new byte[100], TestContext.Current.CancellationToken));
    }

    /// <summary>A minute without a word is the end, but not a slow answer that takes longer than that (#89).</summary>
    [Fact]
    public async Task A_slow_answer_is_not_cut_off_when_the_program_has_said_everything()
    {
        var cancel = TestContext.Current.CancellationToken;
        var (program, client) = await PairAsync();
        var (tor, toTor) = await PairAsync();
        using var ends = new Ends(program, tor);
        await using var torStream = new NetworkStream(toTor, ownsSocket: true);
        await using var clientStream = new NetworkStream(client, ownsSocket: true);
        var time = new FastClock();
        var running = new TcpRelay(clientStream, PipeReader.Create(clientStream), torStream, time).RunAsync(_ => Task.CompletedTask, cancel);

        for (var part = 0; part < 4; part++)
        {
            await tor.SendAsync("x"u8.ToArray(), cancel);
            Assert.Equal(1, await program.ReceiveAsync(new byte[1], cancel).AsTask().WaitAsync(FakeTorLab.Patience, cancel));
            time.Advance(TcpRelay.LongestSilence * 0.7);
        }

        time.Advance(TcpRelay.LongestSilence);
        await running.WaitAsync(FakeTorLab.Patience, cancel);
    }

    private static async Task<(Socket One, Socket Other)> PairAsync()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var one = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        await one.ConnectAsync(listener.LocalEndpoint);
        return (one, await listener.AcceptSocketAsync());
    }

    private sealed record Ends(Socket Program, Socket Tor) : IDisposable
    {
        public void Dispose()
        {
            Program.Dispose();
            Tor.Dispose();
        }
    }

    /// <summary>A connection that can only be read any more.</summary>
    private sealed class OneWay(Socket socket) : NetworkStream(socket, ownsSocket: true)
    {
        public TaskCompletionSource Refused { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Refused.TrySetResult();
            return ValueTask.FromException(new IOException("Gone."));
        }
    }
}
