using System.Collections.Frozen;

namespace FakeTor.Scripts;

/// <summary>Scripts for the usual cases. None has a pause unless its name says so.</summary>
public static class ReadyScripts
{
    private static readonly TorScript Start = new TorScript().Then(new Phase("starting"));

    private static readonly Phase[] LoadingTheList =
        [new("onehop_create"), new("requesting_status"), new("loading_status"), new("loading_keys"), new("requesting_descriptors"), new("loading_descriptors")];

    private static readonly Phase[] FirstCircuit =
        [new("enough_dirinfo"), new("ap_handshake_done"), new("circuit_create"), new("done")];

    public static TorScript StuckAt10 { get; } = Start.Then(new Phase("conn"), new Phase("conn_done"));

    public static TorScript StuckAt50 { get; } = StuckAt10.Then(new Phase("handshake"), new Phase("handshake_done")).Then(LoadingTheList);

    public static TorScript GoodDirectStart { get; } = StuckAt50.Then(FirstCircuit);

    public static TorScript GoodBridgeStart { get; } =
        Start.Then(new Phase("conn_pt"), new Phase("conn_done_pt"), new Phase("conn_done"), new Phase("handshake"), new Phase("handshake_done"))
            .Then(LoadingTheList).Then(FirstCircuit);

    /// <summary>Good, but every step takes seven seconds and a new circuit two: about a minute and a half in all.</summary>
    public static TorScript SlowButGood { get; } = GoodDirectStart.Slowed(TimeSpan.FromSeconds(7)) with { CircuitTime = TimeSpan.FromSeconds(2) };

    /// <summary>The clock of this computer is three hours behind.</summary>
    public static TorScript ClockWrong { get; } = StuckAt10.Then(new Phase("handshake"), new ClockSkew(-10800));

    /// <summary>The transport runs but gets no connection to the bridge. Tor itself only knows "DONE" as the reason.</summary>
    public static TorScript BridgeRefused { get; } = Start.Then(
        new Phase("conn_pt"),
        new Phase("conn_done_pt"),
        new LogLine(LogLevel.Warn, "Proxy Client: unable to connect OR connection (handshaking (proxy)) with 192.0.2.1:443 (\"general SOCKS server failure\")"),
        new Problem("DONE", "DONE"));

    public static TorScript DiesDuringStart { get; } = StuckAt10.Then(new Crash(1));

    /// <summary>Good, and after 30 seconds the program is gone.</summary>
    public static TorScript DiesWhileConnected { get; } = GoodDirectStart.Then(new Pause(TimeSpan.FromSeconds(30)), new Crash(1));

    public static FrozenDictionary<string, TorScript> ByName { get; } = new Dictionary<string, TorScript>
    {
        [nameof(GoodDirectStart)] = GoodDirectStart,
        [nameof(GoodBridgeStart)] = GoodBridgeStart,
        [nameof(SlowButGood)] = SlowButGood,
        [nameof(StuckAt10)] = StuckAt10,
        [nameof(StuckAt50)] = StuckAt50,
        [nameof(ClockWrong)] = ClockWrong,
        [nameof(BridgeRefused)] = BridgeRefused,
        [nameof(DiesDuringStart)] = DiesDuringStart,
        [nameof(DiesWhileConnected)] = DiesWhileConnected,
    }.ToFrozenDictionary();
}
