using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using OnionHop.Tunnel.SingBox;

namespace OnionHop.Helper.Windows;

/// <summary>Where Windows asks the filters. A connection that is opened, one that is accepted, and a packet for somebody else.</summary>
internal enum Layer
{
    ConnectV4,
    ConnectV6,
    AcceptV4,
    AcceptV6,
    ForwardV4,
    ForwardV6,
}

/// <summary>One condition of a filter. Several of the same kind mean "or", different kinds mean "and".</summary>
internal abstract record Match
{
    private Match() { }

    public sealed record Loopback : Match;

    /// <summary>By the name under which the filters know it, see <see cref="ProgramName"/>.</summary>
    public sealed record Program(string Name) : Match;

    /// <summary>The adapter that is used. For a forwarded packet the one where it came in.</summary>
    public sealed record LocalAdapter(ulong Number) : Match;

    /// <summary>Only for forwarded packets: the adapter through which it would leave.</summary>
    public sealed record ForwardAdapter(ulong Number) : Match;

    public sealed record Protocol(byte Number) : Match;

    /// <summary>For ICMP this is the type.</summary>
    public sealed record LocalPort(ushort Port) : Match;

    /// <summary>For ICMP this is the code.</summary>
    public sealed record RemotePort(ushort Port) : Match;

    public sealed record RemoteNetwork(IPNetwork Network) : Match;

    /// <summary>Only for forwarded packets.</summary>
    public sealed record Destination(IPNetwork Network) : Match;
}

/// <summary>A filter in our own words. Of all that match, the one with the highest weight decides, 0 to 15.</summary>
internal sealed record FilterSpec(string Name, Layer Layer, byte Weight, bool Permit, params Match[] Matches)
{
    /// <summary>The same filter has the same key on every computer, so every later helper finds it.</summary>
    public Guid Key => new(SHA256.HashData(Encoding.UTF8.GetBytes($"OnionHop block 1|{Name}|{Layer}")).AsSpan(0, 16));
}

/// <summary>Which filters make up the block. Measured in E2 with Tor starting behind them.</summary>
internal static class BlockPlan
{
    private const byte Udp = 17, IcmpV6 = 58;

    private const byte OnThisComputer = 15, TunnelProgram = 14, Tunnel = 13, AddressOfComputer = 12, ClosedAtHome = 11, Home = 10, Rest = 0;

    private static IReadOnlyList<Layer> Outgoing { get; } = [Layer.ConnectV4, Layer.ConnectV6];

    private static IReadOnlyList<Layer> BothWays { get; } = [Layer.ConnectV4, Layer.ConnectV6, Layer.AcceptV4, Layer.AcceptV6];

    private static IReadOnlyList<Layer> Forwarded { get; } = [Layer.ForwardV4, Layer.ForwardV6];

    private static IReadOnlyList<IPNetwork> HomeV4 { get; } =
        Networks("10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "169.254.0.0/16", "224.0.0.0/24", "239.255.0.0/16", "255.255.255.255/32");

    private static IReadOnlyList<IPNetwork> HomeV6 { get; } = Networks("fe80::/10", "fc00::/7", "ff02::/16", "ff05::/16");

    /// <summary>Addresses that mean something only inside the tunnel, although they look like some at home.</summary>
    private static IReadOnlyList<IPNetwork> NeverAtHome { get; } =
        [.. Networks([.. MadeUpAddresses.AllRanges]).Where(range => HomeOf(range).Any(home => home.Contains(range.BaseAddress)))];

    public static IReadOnlyList<FilterSpec> Build(BlockRequest request) =>
    [
        .. BothWays.Select(layer => new FilterSpec("loopback", layer, OnThisComputer, true, new Match.Loopback())),
        .. BothWays.Select(layer => new FilterSpec("tunnel program", layer, TunnelProgram, true, new Match.Program(request.TunnelProgram))),
        .. request.Adapter == 0 ? [] : BothWays.Select(layer => new FilterSpec("tunnel adapter", layer, Tunnel, true, new Match.LocalAdapter(request.Adapter))),
        .. request.AllowLocalNetwork ? BothWays.Select(layer => new FilterSpec("home network", layer, Home, true, [.. HomeOf(layer).Select(home => new Match.RemoteNetwork(home))])) : [],
        .. request.Only is { } only ? OnlySome(request, only) : Everything(request),
    ];

    private static IEnumerable<FilterSpec> Everything(BlockRequest request) =>
    [
        .. AddressAssignment(),
        .. request.AllowLocalNetwork ? [.. Names([]), .. MadeUp([])] : Array.Empty<FilterSpec>(),
        .. BothWays.Except(Outgoing).Select(layer => new FilterSpec("everything else", layer, Rest, false)),
        .. Forwarded.SelectMany(layer => Forward(request, layer)),
    ];

    /// <summary>
    /// A program that ties itself to an adapter or an address gets past a tunnel. Every filter that closes something names the
    /// programs, because without a name it would close it for all of them.
    /// </summary>
    private static IEnumerable<FilterSpec> OnlySome(BlockRequest request, ChosenPrograms only)
    {
        Match[] programs = [.. only.Programs.Select(program => new Match.Program(program))];
        return
        [
            .. Names([.. programs, new Match.Program(only.NameService)]),
            .. programs.Length > 0 && request.AllowLocalNetwork ? MadeUp(programs) : [],
            .. programs.Length > 0 ? BothWays.Except(Outgoing).Select(layer => new FilterSpec("everything else", layer, Rest, false, programs)) : [],
        ];
    }

    /// <summary>The router must not see names, neither open nor encrypted.</summary>
    private static IEnumerable<FilterSpec> Names(Match[] of) => Outgoing.SelectMany(layer => (FilterSpec[])
    [
        new("no names, port 53", layer, ClosedAtHome, false, [.. of, new Match.RemotePort(53)]),
        new("no names, port 853", layer, ClosedAtHome, false, [.. of, new Match.RemotePort(853)]),
    ]);

    private static IEnumerable<FilterSpec> MadeUp(Match[] of) =>
        NeverAtHome.Select(range => new FilterSpec($"not {range}", LayerOf(range), ClosedAtHome, false, [.. of, new Match.RemoteNetwork(range)]));

    /// <summary>DHCP and the search for neighbours. Without them the computer loses its address behind the block.</summary>
    private static IEnumerable<FilterSpec> AddressAssignment() =>
    [
        .. ((Layer[])[Layer.ConnectV4, Layer.AcceptV4]).Select(layer => new FilterSpec("DHCP", layer, AddressOfComputer, true, new Match.Protocol(Udp), new Match.LocalPort(68), new Match.RemotePort(67))),
        .. ((Layer[])[Layer.ConnectV6, Layer.AcceptV6]).Select(layer => new FilterSpec("DHCPv6", layer, AddressOfComputer, true, new Match.Protocol(Udp), new Match.LocalPort(546), new Match.RemotePort(547))),

        // The question for a router and its answer, the question for a neighbour and its answer, and a better way.
        Icmp(133, Layer.ConnectV6),
        Icmp(134, Layer.AcceptV6),
        Icmp(135, Layer.ConnectV6),
        Icmp(135, Layer.AcceptV6),
        Icmp(136, Layer.ConnectV6),
        Icmp(136, Layer.AcceptV6),
        Icmp(137, Layer.AcceptV6),
    ];

    private static FilterSpec Icmp(ushort type, Layer layer) =>
        new($"neighbours {type}", layer, AddressOfComputer, true, new Match.Protocol(IcmpV6), new Match.LocalPort(type), new Match.RemotePort(0));

    /// <summary>What this computer passes on for others, such as a virtual machine or a phone that uses it as a hotspot.</summary>
    private static IEnumerable<FilterSpec> Forward(BlockRequest request, Layer layer)
    {
        if (request.Adapter != 0)
        {
            yield return new("forwarded into the tunnel", layer, Tunnel, true, new Match.ForwardAdapter(request.Adapter));
            yield return new("forwarded out of the tunnel", layer, Tunnel, true, new Match.LocalAdapter(request.Adapter));
        }

        if (request.AllowLocalNetwork) yield return new("forwarded home network", layer, Home, true, [.. HomeOf(layer).Select(home => new Match.Destination(home))]);
        yield return new("everything else forwarded", layer, Rest, false);
    }

    private static IReadOnlyList<IPNetwork> HomeOf(Layer layer) => layer is Layer.ConnectV4 or Layer.AcceptV4 or Layer.ForwardV4 ? HomeV4 : HomeV6;

    private static IReadOnlyList<IPNetwork> HomeOf(IPNetwork range) => HomeOf(LayerOf(range));

    private static Layer LayerOf(IPNetwork range) => range.BaseAddress.AddressFamily == AddressFamily.InterNetwork ? Layer.ConnectV4 : Layer.ConnectV6;

    private static IPNetwork[] Networks(params string[] texts) => [.. texts.Select(IPNetwork.Parse)];
}
