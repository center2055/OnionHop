using System.Collections.Immutable;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Channels;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Relays;

namespace OnionHop.Core.Engines;

internal sealed class ArtiHopSession : ITorSession
{
    private static readonly TimeSpan TimeToAnswer = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan TimeToStop = TimeSpan.FromSeconds(4);

    private readonly EngineProcess _process;
    private readonly EngineOutput _output;
    private readonly Func<string, bool> _hasExit;
    private readonly TimeProvider _time;
    private readonly bool _withBridges;
    private readonly Channel<BootstrapProgress> _progress = Channel.CreateUnbounded<BootstrapProgress>(new UnboundedChannelOptions { SingleReader = true });
    private readonly TaskCompletionSource _wantedEnd = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource _over = new();

    public ArtiHopSession(EngineStart start, EngineProcess process, EngineOutput output, string config, Func<string, bool> hasExit, TimeProvider time)
    {
        (_process, _output, _hasExit, _time) = (process, output, hasExit, time);
        _withBridges = !start.Bridges.IsEmpty;
        Exited = LiveAsync(config);
    }

    public IAsyncEnumerable<BootstrapProgress> Progress => _progress.Reader.ReadAllAsync();

    public Task<Reason> Exited { get; }

    private static Task<Reason?> HasNoWordForThat => Task.FromResult<Reason?>(new Reason(ReasonCode.ConfigRefused, "ArtiHop has no word for that"));

    public async Task<Reason?> ChangeExitAsync(RelayPin? wanted, CancellationToken cancel)
    {
        if (wanted is RelayPin.Relay) return new Reason(ReasonCode.PinnedExitUnavailable, "ArtiHop can be told a country and no single relay");
        if (ClassicTorEngine.WhyNoExit(wanted, _hasExit) is { } none) return none;
        return await AskAsync($"EXITCOUNTRY {(wanted is RelayPin.Country { Code: var code } ? code : "auto")}", cancel).ConfigureAwait(false);
    }

    public Task<Reason?> ChangeBridgesAsync(ImmutableArray<BridgeLine> bridges, CancellationToken cancel) =>
        Task.FromResult<Reason?>(new Reason(ReasonCode.ConfigRefused, "ArtiHop reads its bridges only at the start"));

    public Task<Reason?> TakeNewRouteAsync(CancellationToken cancel) => AskAsync("NEWNYM", cancel);

    public Task<Reason?> TakeNewRouteOfAsync(string login, CancellationToken cancel) => HasNoWordForThat;

    public Task<Reason?> SetNetworkAsync(bool enabled, CancellationToken cancel) => HasNoWordForThat;

    public Task<RouteInfo> ReadRouteAsync(CancellationToken cancel) =>
        Task.FromResult(new RouteInfo(RouteKnowledge.EngineDoesNotTell, null, _withBridges, null, null));

    public int? CountRequestsOf(string login) => null;

    public Task<TrafficCount?> ReadTrafficAsync(CancellationToken cancel) => Task.FromResult<TrafficCount?>(null);

    public Task<RelayList?> ReadRelaysAsync(CancellationToken cancel) => Task.FromResult<RelayList?>(null);

    public async ValueTask DisposeAsync()
    {
        _wantedEnd.TrySetResult();
        await Exited.ConfigureAwait(false);
    }

    private async Task<Reason> LiveAsync(string config)
    {
        var lines = FollowLinesAsync();
        await Task.WhenAny(_process.Exited, _wantedEnd.Task).ConfigureAwait(false);
        var wanted = !_process.Exited.IsCompleted;
        if (wanted && !OperatingSystem.IsWindows())
        {
            // So it can still save which first relays it uses. Windows has no way to ask, and there it saves often enough.
            _process.CloseInput();
            await _process.WaitAsync(TimeToStop).ConfigureAwait(false);
        }

        await _process.DisposeAsync().ConfigureAwait(false);
        await _over.CancelAsync().ConfigureAwait(false);
        await lines.ConfigureAwait(false);
        _progress.Writer.Complete();
        ArtiHopConfig.Delete(config);
        return wanted || !_process.Exited.IsCompleted
            ? new Reason(ReasonCode.EngineStopped, "OnionHop has ended it")
            : ArtiHopMessages.WhyEnded(_output.LastLines, await _process.Exited.ConfigureAwait(false));
    }

    private async Task FollowLinesAsync()
    {
        var now = new BootstrapProgress(0);
        try
        {
            await foreach (var line in _output.Lines.ReadAllAsync(_over.Token).ConfigureAwait(false))
            {
                var (percent, problem) = (ArtiHopMessages.Percent(line) ?? 0, ArtiHopMessages.ProblemIn(line));
                var next = percent > now.Percent ? new BootstrapProgress(percent) : now;
                if (problem is { } code) next = next with { Problem = new Reason(code, line) };
                if (next == now) continue;
                now = next;
                _progress.Writer.TryWrite(now);
            }
        }
        catch (OperationCanceledException)
        {
            // ArtiHop is gone.
        }
    }

    /// <summary>One command for each connection. The port opens only when it is connected to Tor.</summary>
    private async Task<Reason?> AskAsync(string command, CancellationToken cancel)
    {
        using var limit = new CancellationTokenSource(TimeToAnswer, _time);
        using var over = CancellationTokenSource.CreateLinkedTokenSource(cancel, limit.Token, _over.Token);
        try
        {
            var port = await _output.ControlPort.WaitAsync(over.Token).ConfigureAwait(false);
            using var client = new TcpClient(AddressFamily.InterNetwork);
            await client.ConnectAsync(IPAddress.Loopback, port, over.Token).ConfigureAwait(false);
            await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(command + "\n"), over.Token).ConfigureAwait(false);
            using var reader = new StreamReader(client.GetStream());
            var answer = await reader.ReadLineAsync(over.Token).ConfigureAwait(false);
            return answer == "OK" ? null : new Reason(ReasonCode.ConfigRefused, answer ?? "No answer");
        }
        catch (Exception error) when (error is SocketException or IOException || error is OperationCanceledException && !cancel.IsCancellationRequested)
        {
            return new Reason(ReasonCode.EngineStopped, "ArtiHop does not answer");
        }
    }
}
