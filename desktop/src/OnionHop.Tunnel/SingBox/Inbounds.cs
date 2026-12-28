namespace OnionHop.Tunnel.SingBox;

/// <summary>The ways in: the network adapter, and on Windows a port for .onion names.</summary>
internal static class Inbounds
{
    public const string OnionPort = "onion-in";

    public static IReadOnlyList<Inbound> Build(RoutingPlan plan, TunnelEnvironment environment) =>
        plan.OnionProxyPort is { } port
            ? [Adapter(plan.Options, environment), new("mixed", OnionPort) { Listen = "127.0.0.1", ListenPort = port }]
            : [Adapter(plan.Options, environment)];

    private static Inbound Adapter(TunnelOptions options, TunnelEnvironment environment) => new("tun", "tun-in")
    {
        InterfaceName = environment.InterfaceName,
        Address = options.Ipv6 ? [MadeUpAddresses.Tunnel4, MadeUpAddresses.Tunnel6] : [MadeUpAddresses.Tunnel4],
        AutoRoute = true,
        // Always: without it the system sends what the tunnel does not take past it.
        StrictRoute = true,
        Iproute2TableIndex = environment.System == TunnelSystem.Linux ? LinuxNumbers.Ours : null,
        Iproute2RuleIndex = environment.System == TunnelSystem.Linux ? LinuxNumbers.FirstRule : null,
        // In quarters: Windows takes a tunnel with one route for everything for dead when connections in it fail, and goes
        // past it. Halves are not enough, because the block has some of its own.
        RouteAddress = environment.System != TunnelSystem.Windows ? null
            : ["0.0.0.0/2", "64.0.0.0/2", "128.0.0.0/2", "192.0.0.0/2", .. options.Ipv6 ? (string[])["::/2", "4000::/2", "8000::/2", "c000::/2"] : []],
        Stack = Stack(options.Stack, environment.System),
        Mtu = options.PacketSize,
    };

    private static string Stack(StackKind? wanted, TunnelSystem system) => (system, wanted) switch
    {
        // No other one there: they carry no TCP when the user has closed Windows' firewall for everything from outside, and
        // leave a rule in it behind.
        (TunnelSystem.Windows, _) => "gvisor",
        (TunnelSystem.MacOS, null) => "system",
        (_, StackKind.System) => "system",
        (_, StackKind.Mixed) => "mixed",
        _ => "gvisor",
    };
}
