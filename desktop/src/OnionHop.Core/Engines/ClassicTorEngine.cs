using System.ComponentModel;
using OnionHop.Core.Connecting;
using OnionHop.Core.Runtime;
using OnionHop.Core.TorControl;

namespace OnionHop.Core.Engines;

/// <summary>The Tor of the Tor Project.</summary>
/// <param name="parts">What it needs from outside.</param>
/// <param name="hasExit">Whether the network has an exit in this country, by its two letters.</param>
public sealed class ClassicTorEngine(EngineParts parts, Func<string, bool> hasExit) : ITorEngine
{
    /// <summary>The control port is open before Tor has read its lists of countries, and a slow disk needs long for that.</summary>
    private static readonly TimeSpan TimeForLogin = TimeSpan.FromSeconds(60);

    private static readonly SystemKind System = Systems.Current;

    public TorEngineKind Kind => TorEngineKind.Classic;

    public EngineCapabilities Can =>
        EngineCapabilities.Bridges | EngineCapabilities.UpstreamProxy | EngineCapabilities.ExitCountry | EngineCapabilities.PinnedRelays
        | EngineCapabilities.Route | EngineCapabilities.NewRoute | EngineCapabilities.AppRoutes | EngineCapabilities.OnionServices;

    public async Task<ITorSession> StartAsync(EngineStart start, CancellationToken cancel)
    {
        // Tor would wait for such an exit forever, and at the start does not even say so.
        var reason = File.Exists(ProgramIn(parts.Folders, System)) ? null : new Reason(ReasonCode.EngineMissing, "Tor is gone. A virus scanner may have taken it");
        reason ??= WhyNoExit(start.Route.Exit, hasExit) ?? TransportPrograms.WhyNot(start.Bridges, parts.Folders, System) ?? SocksListeners.WhyNot(start);
        if (reason is not null) throw new ReasonException(reason);

        var password = new TorPassword();
        var torrc = TorrcWriter.Write(start, new TorPlace(System, parts.Folders, Environment.ProcessId, password.Hash()));
        var filter = new LineFilter(parts.Folders, start.UpstreamProxy, start.Bridges);
        var output = new EngineOutput("Tor", "Opened Control listener connection (ready) on 127.0.0.1:", filter, parts.Log, parts.Detail, parts.HasTunnel);
        var process = Run(torrc, output);
        ControlConnection? control = null;
        try
        {
            await Task.WhenAny(output.ControlPort, process.Exited).WaitAsync(TimeForLogin, parts.Time, cancel).ConfigureAwait(false);
            if (!output.ControlPort.IsCompleted) throw new IOException("Tor ended before it could be asked.");

            control = await ControlConnection.OpenAsync(await output.ControlPort.ConfigureAwait(false), parts.Time, cancel).ConfigureAwait(false);
            await TakeOverAsync(control, password, filter, cancel).ConfigureAwait(false);
            return new TorSession(new RunningTor(start, parts, process, control, output, filter), hasExit);
        }
        catch (Exception error)
        {
            if (error is IOException) await process.WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
            var ended = process.Exited.IsCompletedSuccessfully;
            if (control is not null) await control.DisposeAsync().ConfigureAwait(false);
            await process.DisposeAsync().ConfigureAwait(false);
            if (error is not (IOException or TimeoutException)) throw;
            throw new ReasonException(ended ? TorMessages.WhyEnded(output.LastLines, process.Exited.Result) : new Reason(ReasonCode.EngineStopped, "Tor runs but does not answer"));
        }
    }

    /// <summary>Null: any exit, a relay, or a country that has one.</summary>
    internal static Reason? WhyNoExit(RelayPin? pin, Func<string, bool> hasExit) =>
        pin is RelayPin.Country { Code: var code } && !hasExit(code) ? new Reason(ReasonCode.CountryHasNoExit, code) : null;

    /// <summary>
    /// Nothing secret stands in the arguments. "none" is a file that does not exist: without it Tor would also read the
    /// settings of another Tor on this computer.
    /// </summary>
    internal static ProgramStart Describe(EngineFolders folders, string torrc, SystemKind system) =>
        new(ProgramIn(folders, system), ["-f", "-", "--defaults-torrc", "none"], system == SystemKind.Windows ? folders.Data : folders.Tor)
        {
            Input = torrc,
            // Otherwise Tor takes the libraries of the system, or finds none.
            Environment = system == SystemKind.Linux ? new Dictionary<string, string?> { ["LD_LIBRARY_PATH"] = folders.Tor } : [],
        };

    internal static string ProgramIn(EngineFolders folders, SystemKind system) => Path.Combine(folders.Tor, system.ProgramFile("tor"));

    private EngineProcess Run(string torrc, EngineOutput output)
    {
        try
        {
            return EngineProcess.Start(Describe(parts.Folders, torrc, System), parts.TieToUs, output.Take, parts.Time);
        }
        catch (Win32Exception error)
        {
            throw new ReasonException(new Reason(ReasonCode.EngineMissing, EngineProcess.WhyNotStarted(error)));
        }
    }

    /// <summary>Only the last of these lets Tor out into the network. By then it ends together with this connection.</summary>
    private static async Task TakeOverAsync(ControlConnection control, TorPassword password, LineFilter filter, CancellationToken cancel)
    {
        await AskAsync($"AUTHENTICATE \"{password.Text}\"", TimeForLogin).ConfigureAwait(false);
        await AskAsync("TAKEOWNERSHIP", TimeForLogin).ConfigureAwait(false);
        await AskAsync("SETEVENTS STATUS_CLIENT STREAM CIRC", TimeForLogin).ConfigureAwait(false);
        await AskAsync("SETCONF DisableNetwork=0", TimeForLogin).ConfigureAwait(false);

        async Task AskAsync(string command, TimeSpan limit)
        {
            var answer = await control.AskAsync(command, limit, cancel).ConfigureAwait(false);
            if (answer.IsOk) return;
            var text = filter.Clean(answer.Text);
            throw new ReasonException(new Reason(TorMessages.ProblemIn(text, withBridges: true) ?? ReasonCode.ConfigRefused, text));
        }
    }
}
