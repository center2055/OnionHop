using System.Globalization;
using OnionHop.Core.Computer;
using OnionHop.Core.Engines;
using OnionHop.Core.Net;
using OnionHop.Core.Planning;
using OnionHop.Core.Runtime;

namespace OnionHop.Core.Connecting;

/// <summary>Puts together what a real connection needs. The app and the command line both ask here, so they connect in the same way.</summary>
internal static class RealParts
{
    /// <param name="computer">The computer it runs on.</param>
    /// <param name="memory">What worked in which network.</param>
    /// <param name="bridges">The known bridges and their test.</param>
    /// <param name="hasExit">Whether Tor has an exit in this country, by its two letters.</param>
    /// <param name="tunnel">The helper with admin rights and what goes with it.</param>
    public static ConnectionParts Of(ComputerParts computer, NetworkMemoryFile memory, BridgeKnowledge bridges, Func<string, bool> hasExit, TunnelParts tunnel)
    {
        var (time, log) = (computer.Time, computer.Log);
        return new ConnectionParts
        {
            IsOldVersionOpen = computer.IsOldVersionOpen,
            PrepareFiles = new RuntimeFiles(computer.Package, computer.Programs, time, log).PrepareAsync,
            CreateEngine = (kind, folders) =>
            {
                var parts = new EngineParts(folders, computer.TieToUs, time, log);
                return kind == TorEngineKind.ArtiHop ? new ArtiHopEngine(parts, hasExit) : new ClassicTorEngine(parts, hasExit);
            },
            Bridges = bridges,
            Network = new NetworkParts(computer.Network, memory, () => LanAddressFinder.ReadCards(), new InternetTest(InternetTest.Addresses, time).AnybodyAnswersAsync),
            CheckTraffic = new TrafficCheck(TrafficCheck.Pages, PageThroughTor.OpenAsync, time).RunAsync,
            SystemProxy = computer.SystemProxy,
            IsListening = computer.IsListening,
            Tunnel = tunnel,
            Time = time,
            Random = Random.Shared,
            Log = log,
        };
    }

    /// <summary>
    /// What this computer says about its country. Not the language of OnionHop itself: whoever reads it in Persian is not in
    /// Iran for that.
    /// </summary>
    public static CountrySignals SignalsOfThisComputer() =>
        new(Chosen: null, Remembered: null, TimeZoneInfo.Local.Id, [CultureInfo.InstalledUICulture.Name, CultureInfo.CurrentCulture.Name]);
}
