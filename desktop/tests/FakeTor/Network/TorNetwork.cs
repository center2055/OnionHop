using System.Net;
using FakeTor.Configuration;
using FakeTor.Socks;

namespace FakeTor.Network;

/// <summary>The circuits and streams of one FakeTor. All of it is guarded by the gate.</summary>
internal sealed class TorNetwork(FakeTorProcess tor)
{
    private static readonly TimeSpan StandardDirtiness = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan StandardSocksTimeout = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan PauseBetweenNyms = TimeSpan.FromSeconds(10);

    private readonly List<TorCircuit> _circuits = [];
    private readonly List<TorStream> _streams = [];
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _lastCircuit;
    private int _lastStream;
    private int _nym;
    private DateTimeOffset _lastNym = DateTimeOffset.MinValue;
    private bool _nymIsWaiting;
    private bool _startIsDone;

    public bool IsReady { get; private set; }

    public long BytesRead { get; private set; }

    public long BytesWritten { get; private set; }

    public IEnumerable<string> CircuitLines => _circuits.Select(circuit => $"{circuit.Id} {circuit.State} {circuit.Describe()}");

    public IEnumerable<string> StreamLines =>
        _streams.Select(stream => $"{stream.Id} {stream.State} {stream.Circuit?.Id ?? 0} {stream.Target}");

    /// <summary>The open connections to a first relay or bridge.</summary>
    public IEnumerable<string> RelayLines => _circuits.Select(circuit => $"{circuit.Path[0].LongName} CONNECTED").Distinct();

    /// <summary>The start is done: the first circuit is there and waiting streams go on.</summary>
    public void BecomeReady()
    {
        lock (tor.Gate)
        {
            if (IsReady)
                return;
            IsReady = true;
            _startIsDone = true;
            Launch(null, TimeSpan.Zero);
            Changed();
        }
    }

    public TorStream Open(SocksRequest request, PortLine port, EndPoint? source)
    {
        lock (tor.Gate)
        {
            bool byLogin = !port.Has("NoIsolateSOCKSAuth");
            var device = port.Has("NoIsolateClientAddr") ? null : (source as IPEndPoint)?.Address;
            var isolation = new Isolation(byLogin ? request.User : null, byLogin ? request.Password : null, device, port.Text, _nym);
            var stream = new TorStream(++_lastStream, request.Command != SocksCommand.Connect, request.Host, request.Port, isolation, source);
            _streams.Add(stream);
            Report(stream, stream.State);
            return stream;
        }
    }

    /// <summary>Waits for a circuit that the stream may use. False if there was none in the time of SocksTimeout.</summary>
    public async Task<bool> AttachAsync(TorStream stream, CancellationToken cancel)
    {
        var end = tor.Time.GetUtcNow() + tor.Options.Interval("SocksTimeout", StandardSocksTimeout);
        while (true)
        {
            Task changed;
            lock (tor.Gate)
            {
                if (TryAttach(stream))
                    return true;
                changed = _changed.Task;
            }
            var left = end - tor.Time.GetUtcNow();
            try
            {
                await changed.WaitAsync(left > TimeSpan.Zero ? left : TimeSpan.Zero, tor.Time, cancel);
            }
            catch (TimeoutException)
            {
                return false;
            }
        }
    }

    /// <summary>Moves the stream on and tells the controllers.</summary>
    public void Report(TorStream stream, string state, StreamEnd? end = null)
    {
        lock (tor.Gate)
        {
            if (state != "REMAP")
                stream.State = state;
            tor.Raise("STREAM", stream.Describe(state, end));
        }
    }

    public void Close(TorStream stream, StreamEnd end)
    {
        lock (tor.Gate)
        {
            Report(stream, "CLOSED", end);
            _streams.Remove(stream);
            if (stream.Circuit is not { } circuit)
                return;
            circuit.Streams.Remove(stream);
            if (circuit.Retired && circuit.Streams.Count == 0)
                Close(circuit, "FINISHED");
        }
    }

    public bool CloseCircuit(string id)
    {
        lock (tor.Gate)
        {
            if (_circuits.Find(circuit => $"{circuit.Id}" == id) is not { } circuit)
                return false;
            Close(circuit, "REQUESTED");
            KeepOneReady();
            return true;
        }
    }

    /// <summary>SIGNAL NEWNYM. Tor does it at most every ten seconds: one more waits, and all later ones are merged into that one.</summary>
    public void RequestNewNym()
    {
        lock (tor.Gate)
        {
            var wait = _lastNym - tor.Time.GetUtcNow() + PauseBetweenNyms;
            if (wait <= TimeSpan.Zero)
            {
                BeginNewNym();
                return;
            }
            tor.Log.Notice($"Rate limiting NEWNYM request: delaying by {Math.Ceiling(wait.TotalSeconds)} second(s)");
            if (_nymIsWaiting)
                return;
            _nymIsWaiting = true;
            tor.Tasks.Run(async cancel =>
            {
                await Task.Delay(wait, tor.Time, cancel);
                BeginNewNym();
            });
        }
    }

    /// <summary>Other relays were chosen, so no circuit that exists is right any more.</summary>
    public void AbandonCircuits()
    {
        lock (tor.Gate)
        {
            foreach (var circuit in _circuits.ToList())
                Retire(circuit);
            KeepOneReady();
            Changed();
        }
    }

    public int TimesSwitchedOff { get; private set; }

    /// <summary>DisableNetwork is set: everything ends, and Tor no longer says that it can make circuits.</summary>
    public void SwitchOff()
    {
        lock (tor.Gate)
        {
            IsReady = false;
            TimesSwitchedOff++;
            foreach (var stream in _streams)
                CutOff(stream, "HIBERNATING");
            foreach (var circuit in _circuits.ToList())
                Close(circuit, "CHANNEL_CLOSED");
        }
    }

    /// <summary>DisableNetwork is gone. A start that was done before is not played again, Tor only makes a new circuit.</summary>
    public void SwitchOn()
    {
        lock (tor.Gate)
        {
            if (!_startIsDone)
                return;
            BecomeReady();
            tor.Raise("STATUS_CLIENT", "NOTICE CIRCUIT_ESTABLISHED");
        }
    }

    public void Count(int read, int written)
    {
        lock (tor.Gate)
        {
            BytesRead += read;
            BytesWritten += written;
        }
    }

    /// <summary>Waits as long as DisableNetwork is set.</summary>
    public Task WaitUntilOnAsync(CancellationToken cancel) => WaitUntilAsync(() => !tor.Options.IsOn("DisableNetwork"), cancel);

    public async Task WaitUntilAsync(Func<bool> condition, CancellationToken cancel)
    {
        while (true)
        {
            Task changed;
            lock (tor.Gate)
            {
                if (condition())
                    return;
                changed = _changed.Task;
            }
            await changed.WaitAsync(cancel);
        }
    }

    /// <summary>Everybody who waits looks again.</summary>
    public void Changed()
    {
        lock (tor.Gate)
        {
            _changed.SetResult();
            _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    /// <summary>From now on no old stream and no new one share a circuit. Circuits that nobody used stay.</summary>
    private void BeginNewNym()
    {
        lock (tor.Gate)
        {
            _nym++;
            _nymIsWaiting = false;
            _lastNym = tor.Time.GetUtcNow();
            foreach (var circuit in _circuits.Where(circuit => circuit.UsedBy is not null).ToList())
                Retire(circuit);
            tor.Raise("SIGNAL", "NEWNYM");
        }
    }

    private bool TryAttach(TorStream stream)
    {
        if (!IsReady || tor.Options.IsOn("DisableNetwork"))
            return false;
        RetireOldCircuits();
        if (Find(stream.Isolation) is not { } circuit)
        {
            if (_circuits.Exists(c => !c.IsBuilt && (c.WantedBy is null || c.WantedBy == stream.Isolation)))
                return false;
            Launch(stream.Isolation, tor.Script.CircuitTime);
            if (Find(stream.Isolation) is not { } launched)
                return false;
            circuit = launched;
        }
        if (circuit.UsedBy is null)
            circuit.DirtySince = tor.Time.GetUtcNow();
        circuit.UsedBy ??= stream.Isolation;
        circuit.Streams.Add(stream);
        stream.Circuit = circuit;
        KeepOneReady();
        return true;
    }

    /// <summary>A circuit that already carries streams of this kind, or else a clean one.</summary>
    private TorCircuit? Find(Isolation isolation)
    {
        var usable = _circuits.Where(circuit => circuit.IsBuilt && !circuit.Retired).ToList();
        return usable.Find(circuit => circuit.UsedBy == isolation) ?? usable.Find(circuit => circuit.UsedBy is null);
    }

    private void RetireOldCircuits()
    {
        var oldest = tor.Time.GetUtcNow() - tor.Options.Interval("MaxCircuitDirtiness", StandardDirtiness);
        foreach (var circuit in _circuits.Where(circuit => circuit.UsedBy is not null && circuit.DirtySince <= oldest).ToList())
            Retire(circuit);
    }

    /// <summary>Tor always has an unused circuit in stock, so a new route is there before an app asks for it. Tor looks once a second, FakeTor at once.</summary>
    private void KeepOneReady()
    {
        if (IsReady && !_circuits.Exists(circuit => circuit.UsedBy is null))
            Launch(null, tor.Script.CircuitTime);
    }

    private void Launch(Isolation? wantedBy, TimeSpan time)
    {
        if (new PathChooser(tor.Options, tor.Config.Bridges, tor.Script.Relays).Choose(_lastCircuit) is not { } path)
            return;
        var circuit = new TorCircuit(++_lastCircuit, path, tor.Time.GetUtcNow(), wantedBy);
        _circuits.Add(circuit);
        Report(circuit, "LAUNCHED");
        tor.Tasks.Run(cancel => BuildAsync(circuit, time / path.Count, cancel));
    }

    private async Task BuildAsync(TorCircuit circuit, TimeSpan timeOfHop, CancellationToken cancel)
    {
        while (!circuit.IsBuilt)
        {
            if (timeOfHop > TimeSpan.Zero)
                await Task.Delay(timeOfHop, tor.Time, cancel);
            lock (tor.Gate)
            {
                if (!_circuits.Contains(circuit))
                    return;
                circuit.HopsBuilt++;
                Report(circuit, "EXTENDED");
            }
        }
        lock (tor.Gate)
        {
            Report(circuit, "BUILT");
            Changed();
        }
    }

    private void Retire(TorCircuit circuit)
    {
        circuit.Retired = true;
        if (circuit.Streams.Count == 0)
            Close(circuit, "FINISHED");
    }

    private void Close(TorCircuit circuit, string reason)
    {
        _circuits.Remove(circuit);
        Report(circuit, "CLOSED", $" REASON={reason}");
        foreach (var stream in circuit.Streams)
            CutOff(stream, "DESTROY");
    }

    /// <summary>The session of the stream notices it later on its own thread and then closes the stream.</summary>
    private void CutOff(TorStream stream, string reason)
    {
        stream.CutReason ??= new(reason);
        tor.Tasks.Run(_ => stream.CutAsync());
    }

    private void Report(TorCircuit circuit, string state, string reason = "") =>
        tor.Raise("CIRC", $"{circuit.Id} {state} {circuit.Describe()}{reason}");
}
