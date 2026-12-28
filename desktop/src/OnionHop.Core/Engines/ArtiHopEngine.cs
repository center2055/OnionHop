using System.ComponentModel;
using OnionHop.Core.Connecting;
using OnionHop.Core.Runtime;
using OnionHop.Core.TorControl;

namespace OnionHop.Core.Engines;

/// <summary>Our own small client on top of Arti, the Tor in Rust. For experts: it is quicker and can do less.</summary>
/// <param name="parts">What it needs from outside.</param>
/// <param name="hasExit">Whether the network has an exit in this country, by its two letters.</param>
public sealed class ArtiHopEngine(EngineParts parts, Func<string, bool> hasExit) : ITorEngine
{
    /// <summary>
    /// ArtiHop does not notice when OnionHop is killed. On Windows the system ends it with us. Elsewhere this shell stands
    /// between: when its input closes, because we are gone or want to stop, it asks ArtiHop to end and helps after a while.
    /// The third file is that input, because a shell gives its programs in the background none.
    /// </summary>
    private const string EndsWithUs =
        """
        exec 3<&0
        "$0" "$@" 3<&- & engine=$!
        (cat; kill $engine; sleep 3; kill -9 $engine) <&3 3<&- >/dev/null 2>&1 & watch=$!
        wait $engine 2>/dev/null; code=$?
        kill $watch 2>/dev/null
        exit $code
        """;

    private static readonly SystemKind System = Systems.Current;

    public TorEngineKind Kind => TorEngineKind.ArtiHop;

    public EngineCapabilities Can => EngineCapabilities.Bridges | EngineCapabilities.ExitCountry | EngineCapabilities.NewRoute;

    public Task<ITorSession> StartAsync(EngineStart start, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        var reason = File.Exists(ProgramIn(parts.Folders, System)) ? null : new Reason(ReasonCode.EngineMissing, "ArtiHop is gone. A virus scanner may have taken it");
        reason ??= WhatItCannotDo(start) ?? ClassicTorEngine.WhyNoExit(start.Route.Exit, hasExit)
            ?? TransportPrograms.WhyNot(start.Bridges, parts.Folders, System) ?? SocksListeners.WhyNot(start);
        if (reason is not null) throw new ReasonException(reason);
        if (start.Options.Ipv6 is not null) parts.Log("ArtiHop decides about IPv6 by itself, the setting is only for Tor");

        var file = Path.Combine(parts.Folders.Data, "artihop.toml");
        var output = new EngineOutput("ArtiHop", ArtiHopMessages.ControlPortIsOpen, new LineFilter(parts.Folders, start.UpstreamProxy, start.Bridges), parts.Log);
        try
        {
            WriteConfig(start, file);
            var process = EngineProcess.Start(Describe(parts.Folders, ArtiHopConfig.Arguments(start, file), System), parts.TieToUs, output.Take, parts.Time);
            return Task.FromResult<ITorSession>(new ArtiHopSession(start, process, output, file, hasExit, parts.Time));
        }
        catch (Exception error) when (error is Win32Exception or IOException or UnauthorizedAccessException)
        {
            ArtiHopConfig.Delete(file);
            throw new ReasonException(new Reason(ReasonCode.EngineMissing, error is Win32Exception refused ? EngineProcess.WhyNotStarted(refused) : "Its settings cannot be written"));
        }
    }

    /// <summary>The page does not offer these. A saved choice or the command line can still ask for them.</summary>
    private static Reason? WhatItCannotDo(EngineStart start) => start switch
    {
        { UpstreamProxy: not null } => new Reason(ReasonCode.UpstreamProxyFailed, "ArtiHop cannot go through a proxy"),
        { Route.First: not null } => new Reason(ReasonCode.PinnedFirstRelayUnavailable, "ArtiHop chooses the first relay itself"),
        { Route.Exit: RelayPin.Relay } => new Reason(ReasonCode.PinnedExitUnavailable, "ArtiHop can be told a country and no single relay"),
        { Share.OnlyOn: not null } => new Reason(ReasonCode.ConfigRefused, "ArtiHop listens on this computer or on all addresses"),
        _ => null,
    };

    private void WriteConfig(EngineStart start, string file)
    {
        // What it remembers about bridges does not fit the next ones. State and cache only fit together (3.12).
        var data = Path.Combine(parts.Folders.Data, start.Bridges.IsEmpty ? "artihop" : "artihop-bridges");
        if (!start.Bridges.IsEmpty && Directory.Exists(data)) Directory.Delete(data, recursive: true);

        File.Delete(file);
        var forUs = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) forUs.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using var writer = new StreamWriter(file, forUs);
        writer.Write(ArtiHopConfig.Write(start, data, TransportPrograms.FullPath(parts.Folders, System)));
    }

    internal static string ProgramIn(EngineFolders folders, SystemKind system) => Path.Combine(folders.ArtiHop, system.ProgramFile("artihop"));

    internal static ProgramStart Describe(EngineFolders folders, IEnumerable<string> arguments, SystemKind system)
    {
        var windows = system == SystemKind.Windows;
        var program = ProgramIn(folders, system);
        return new ProgramStart(windows ? program : "/bin/sh", windows ? [.. arguments] : ["-c", EndsWithUs, program, .. arguments], folders.Data)
        {
            EndsWithInput = !windows,
            // The first would change what it prints, and with colors nothing in a line is found.
            Environment = new Dictionary<string, string?> { ["RUST_LOG"] = null, ["NO_COLOR"] = "1" },
        };
    }
}
