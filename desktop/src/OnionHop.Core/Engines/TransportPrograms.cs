using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Globalization;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Runtime;

namespace OnionHop.Core.Engines;

/// <summary>
/// Which program carries which kind of bridge. In code and not in a file of the user as in 3.x, where an old file kept old
/// programs alive.
/// </summary>
internal static class TransportPrograms
{
    /// <summary>One program for all, also for WebTunnel: only this one can go through an upstream proxy (#88).</summary>
    private const string Lyrebird = "lyrebird";

    /// <summary>Tor's folder is the work folder, or Tor looks there first (Windows).</summary>
    private const string Folder = "pluggable_transports";

    private static readonly TimeSpan TimeForTrial = TimeSpan.FromSeconds(3);

    private static readonly IReadOnlyList<Transport> Kinds = [Transport.Meek, Transport.Obfs4, Transport.Snowflake, Transport.WebTunnel];

    /// <summary>Tor's names of all kinds that the program knows.</summary>
    public static IEnumerable<string> Names => Kinds.Select(kind => kind.TorName()!);

    /// <summary>
    /// All kinds, so that a running Tor can take bridges of another kind. The path is relative, because Tor cuts this line
    /// at every blank and knows no quotes here (#51).
    /// </summary>
    public static string PluginLine(EngineStart start, SystemKind system)
    {
        var separator = system == SystemKind.Windows ? '\\' : '/';
        var names = HasSnowflake(start) ? Names : Names.Where(name => name != Transport.Snowflake.TorName());
        return $"{string.Join(',', names)} exec {Folder}{separator}{system.ProgramFile(Lyrebird)}";
    }

    /// <summary>
    /// Snowflake needs a proxy that also takes UDP. lyrebird tries that at its start if it only hears the name, and if the
    /// proxy of the user does not, it ends, and with it all other kinds (measured, #88). So behind a proxy the name is there
    /// only if there are such bridges.
    /// </summary>
    public static bool HasSnowflake(EngineStart start) => start.UpstreamProxy is null || start.Bridges.Any(bridge => bridge.Transport == Transport.Snowflake);

    /// <summary>If not, Tor itself goes to the bridges, also through the proxy of the user.</summary>
    public static bool AreNeeded(ImmutableArray<BridgeLine> bridges) => bridges.Any(bridge => bridge.Transport != Transport.Plain);

    public static string FullPath(EngineFolders folders, SystemKind system) => Path.Combine(folders.Tor, Folder, system.ProgramFile(Lyrebird));

    /// <summary>
    /// What would keep Tor at 0 percent forever: with a kind that has no program it waits without an error. Null: all fits.
    /// </summary>
    public static Reason? WhyNot(ImmutableArray<BridgeLine> bridges, EngineFolders folders, SystemKind system)
    {
        if (!AreNeeded(bridges)) return null;
        if (bridges.Select(bridge => bridge.Transport).Except([.. Kinds, Transport.Plain]).ToList() is [var kind, ..]) return new Reason(ReasonCode.TransportDidNotStart, $"There is no program for {kind}");
        return File.Exists(FullPath(folders, system)) ? null : new Reason(ReasonCode.TransportDidNotStart, "The file is gone. A virus scanner may have taken it");
    }

    /// <summary>How Tor starts the program, but without Tor. It says which ports it has, and ends when its input is closed.</summary>
    /// <param name="folders">Where the program is.</param>
    /// <param name="system">Decides about the name of the file.</param>
    /// <param name="names">Tor's names of the kinds that are needed.</param>
    /// <param name="proxy">The proxy of the user.</param>
    public static ProgramStart StartWithoutTor(EngineFolders folders, SystemKind system, IEnumerable<string> names, UpstreamProxy? proxy) => new(FullPath(folders, system), [], folders.Tor)
    {
        Environment = new Dictionary<string, string?>
        {
            ["TOR_PT_MANAGED_TRANSPORT_VER"] = "1",
            ["TOR_PT_STATE_LOCATION"] = Path.Combine(folders.Data, "pt_state"),
            ["TOR_PT_EXIT_ON_STDIN_CLOSE"] = "1",
            ["TOR_PT_CLIENT_TRANSPORTS"] = string.Join(',', names),
            ["TOR_PT_PROXY"] = proxy is null ? null : AddressOf(proxy),
        },
    };

    /// <summary>
    /// Finds out why the bridge program does not start, after Tor has said only that it does not (#74). It is started once
    /// in the same way, and ends by itself because its input is closed.
    /// </summary>
    public static async Task<Reason> WhyFailedAsync(EngineFolders folders, SystemKind system, TimeProvider time, CancellationToken cancel)
    {
        var words = new ConcurrentQueue<string>();
        var start = StartWithoutTor(folders, system, Names, proxy: null);
        try
        {
            var program = EngineProcess.Start(start, tieToUs: null, words.Enqueue, time);
            await using (program.ConfigureAwait(false)) await program.WaitAsync(TimeForTrial).WaitAsync(cancel).ConfigureAwait(false);
            var error = words.FirstOrDefault(line => line.Contains("ERROR", StringComparison.Ordinal));
            return new Reason(ReasonCode.TransportDidNotStart, error ?? "It can be started, but does not work together with Tor");
        }
        catch (Win32Exception error)
        {
            return new Reason(ReasonCode.TransportDidNotStart, EngineProcess.WhyNotStarted(error));
        }
    }

    /// <summary>The login stands in front of the address, so every sign in it that has a meaning there is escaped.</summary>
    private static string AddressOf(UpstreamProxy proxy)
    {
        var login = proxy.User is null ? "" : $"{Uri.EscapeDataString(proxy.User)}:{Uri.EscapeDataString(proxy.Password ?? "")}@";
        var host = proxy.Host.Contains(':', StringComparison.Ordinal) ? $"[{proxy.Host}]" : proxy.Host;
        return string.Create(CultureInfo.InvariantCulture, $"{(proxy.Kind == UpstreamProxyKind.Https ? "http" : "socks5")}://{login}{host}:{proxy.Port}");
    }
}
