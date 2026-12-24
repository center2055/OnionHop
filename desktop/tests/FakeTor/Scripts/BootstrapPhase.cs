using System.Collections.Frozen;

namespace FakeTor.Scripts;

/// <summary>The steps of a start in Tor's own numbers and words.</summary>
internal sealed record BootstrapPhase(int Percent, string Tag, string Summary)
{
    private static readonly BootstrapPhase[] InOrder =
    [
        new(0, "starting", "Starting"),
        new(1, "conn_pt", "Connecting to pluggable transport"),
        new(2, "conn_done_pt", "Connected to pluggable transport"),
        new(3, "conn_proxy", "Connecting to proxy"),
        new(4, "conn_done_proxy", "Connected to proxy"),
        new(5, "conn", "Connecting to a relay"),
        new(10, "conn_done", "Connected to a relay"),
        new(14, "handshake", "Handshaking with a relay"),
        new(15, "handshake_done", "Handshake with a relay done"),
        new(20, "onehop_create", "Establishing an encrypted directory connection"),
        new(25, "requesting_status", "Asking for networkstatus consensus"),
        new(30, "loading_status", "Loading networkstatus consensus"),
        new(40, "loading_keys", "Loading authority key certs"),
        new(45, "requesting_descriptors", "Asking for relay descriptors"),
        new(50, "loading_descriptors", "Loading relay descriptors"),
        new(75, "enough_dirinfo", "Loaded enough directory info to build circuits"),
        new(76, "ap_conn_pt", "Connecting to pluggable transport to build circuits"),
        new(77, "ap_conn_done_pt", "Connected to pluggable transport to build circuits"),
        new(78, "ap_conn_proxy", "Connecting to proxy to build circuits"),
        new(79, "ap_conn_done_proxy", "Connected to proxy to build circuits"),
        new(80, "ap_conn", "Connecting to a relay to build circuits"),
        new(85, "ap_conn_done", "Connected to a relay to build circuits"),
        new(89, "ap_handshake", "Finishing handshake with a relay to build circuits"),
        new(90, "ap_handshake_done", "Handshake finished with a relay to build circuits"),
        new(95, "circuit_create", "Establishing a Tor circuit"),
        new(100, "done", "Done"),
    ];

    public static FrozenDictionary<string, BootstrapPhase> ByTag { get; } = InOrder.ToFrozenDictionary(phase => phase.Tag);

    public override string ToString() => $"BOOTSTRAP PROGRESS={Percent} TAG={Tag} SUMMARY=\"{Summary}\"";
}
