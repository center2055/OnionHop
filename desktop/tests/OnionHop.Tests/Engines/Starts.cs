using System.Collections.Immutable;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Engines;
using OnionHop.Core.Runtime;
using OnionHop.Core.TorControl;

namespace OnionHop.Tests.Engines;

/// <summary>Starts and bridges for the tests of the engines. All addresses are from the ranges for documentation.</summary>
internal static class Starts
{
    public const string Print = "0123456789ABCDEF0123456789ABCDEF01234567";

    public static BridgeLine Obfs4 { get; } = new(
        Transport.Obfs4, "192.0.2.7", 443, Print, [new("cert", "SECRETCERT/abc+def"), new("iat-mode", "0")]);

    public static BridgeLine WebTunnel { get; } = new(
        Transport.WebTunnel, "2001:db8::7", 443, Print, [new("url", "https://front.example.org/SecretPath"), new("ver", "0.0.1")]);

    public static BridgeLine Snowflake { get; } = new(
        Transport.Snowflake, "192.0.2.3", 80, Print,
        [new("fingerprint", Print), new("url", "https://broker.example.net/"), new("fronts", "one.example.com,two.example.com"), new("ice", "stun:stun.example.org:3478")]);

    public static BridgeLine Plain { get; } = new(Transport.Plain, "192.0.2.8", 443, Print, []);

    public static EngineStart Direct(int port = 9050) =>
        new(port, [], new RouteChoice(null, null), null, null, new TorOptions(null, null, 0, []));

    public static EngineStart With(this EngineStart start, params ImmutableArray<BridgeLine> bridges) => start with { Bridges = bridges };

    /// <summary>Behind a proxy that takes no UDP, as most do.</summary>
    public static EngineStart Behind(this EngineStart start, UpstreamProxyKind kind) => start with { UpstreamProxy = new(kind, "192.0.2.1", 1080, null, null) };

    public static EngineStart Exit(this EngineStart start, string country) => start with { Route = start.Route with { Exit = new RelayPin.Country(country) } };

    public static string Torrc(this EngineStart start, SystemKind system = SystemKind.Linux, string root = "/home/jane/.local/share/OnionHop") =>
        TorrcWriter.Write(start, new TorPlace(system, new EngineFolders(root), 4711, "16:HASH"));

    public static Reason Refusal(this EngineStart start) => Assert.Throws<ReasonException>(() => start.Torrc()).Reason;
}
