using OnionHop.Core.Bridges.Supply;
using OnionHop.Core.Bridges.Testing;
using OnionHop.Core.Computer;
using OnionHop.Core.Covering;
using OnionHop.Core.Engines;
using OnionHop.Core.Net;
using OnionHop.Core.Planning;
using OnionHop.Core.Runtime;
using OnionHop.Core.Storage;
using OnionHop.Tunnel;

namespace OnionHop.Core.Connecting;

/// <summary>The one place that puts together what a real connection needs, so the app and the command line connect in the same way.</summary>
internal static class RealParts
{
    /// <param name="computer">The computer it runs on.</param>
    /// <param name="data">Has the memory of the networks.</param>
    /// <param name="supply">The known bridges, and where newer ones come from.</param>
    /// <param name="helper">Has the admin rights for the tunnel.</param>
    /// <param name="web">Asks the websites that prove a connection.</param>
    public static ConnectionParts Of(ComputerParts computer, UserData data, BridgeSupply supply, ITunnelHost helper, RouteClient web)
    {
        var (time, log) = (computer.Time, computer.Log);
        var plans = new TunnelPlans(computer.OwnProgram, computer.RealPath, Systems.Current, data.SiteLists.ListOf);
        helper.Happened += said =>
        {
            if (said is HelperEvent.ListLeftOut(var name)) data.SiteLists.Doubt(name);
        };
        return new ConnectionParts
        {
            IsOldVersionOpen = computer.IsOldVersionOpen,
            PrepareFiles = new RuntimeFiles(computer.Package, computer.Programs, time, log).PrepareAsync,
            CreateEngine = (kind, folders) => kind == TorEngineKind.ArtiHop
                ? new ArtiHopEngine(PartsIn(folders), HasExit)
                : new ClassicTorEngine(PartsIn(folders), HasExit),
            Bridges = new BridgeKnowledge(
                () => ListsOf(supply.Known),
                TestAsync,
                (port, country, end) => supply.KeepFreshAsync(WebWay.ThroughTor.ForLists(port), country, end),
                BundledData.Countries,
                () => new CountrySignals(Chosen: null, Remembered: null, time.LocalTimeZone.Id, computer.Languages)),
            Network = new NetworkParts(computer.Network, data.Networks, () => LanAddressFinder.ReadCards(), new InternetTest(InternetTest.Addresses, time).AnybodyAnswersAsync),
            CheckTraffic = new TrafficCheck(TrafficCheck.Pages, web, time).RunAsync,
            SystemProxy = computer.SystemProxy,
            IsListening = computer.IsListening,
            Tunnel = new TunnelParts(
                helper,
                plans.ProgramsIn,
                plans.Next,
                new TunnelProof(web.AskAsync, time, log).RunAsync,
                request => TunnelPlanner.WhyNot(request, Systems.Current, computer.CanBlock()))
            {
                Detail = computer.Detail,
                KeepLists = (port, rules, end) => data.SiteLists.KeepFreshAsync(web.AskAsync, WebWay.ThroughTor.ForSiteLists(port), rules, end),
            },
            Time = time,
            Random = Random.Shared,
            Log = log,
        };

        // The page offers the countries of both lists, and the one in this program gets old.
        bool HasExit(string country) => BundledData.HasExit(country) || data.Relays.Current.HasExit(country);

        EngineParts PartsIn(EngineFolders folders) => new(folders, computer.TieToUs, time, log) { Detail = computer.Detail, HasTunnel = () => helper.IsRunning };

        async Task<BridgeTestResult> TestAsync(BridgeTestOrder order, CancellationToken cancel)
        {
            var tester = new BridgeTester(PartsIn(order.Folders), order.Input.Request.UpstreamProxy);
            return (await tester.TestAsync(order.Plan, order.Input, Random.Shared, cancel).ConfigureAwait(false)).ForPlan();
        }
    }

    private static BridgeLists ListsOf(KnownBridges known) => new(known.All, known.Advice, known.FromTor);
}
