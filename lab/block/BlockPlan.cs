using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace OnionHop.Lab.Block;

/// <summary>What the block has to let out. It is stored next to the filters, so that any later instance can read it back.</summary>
/// <param name="Program">Full path of the tunnel program (sing-box). The only program that may leave the computer.</param>
/// <param name="TunnelLuid">LUID of the tunnel adapter, 0 while there is none yet.</param>
/// <param name="AllowLocalNetwork">Home network open, but never ports 53 and 853 (DNS and DNS over TLS) there.</param>
/// <param name="LabPrograms">ONLY FOR THE EXPERIMENT: programs of the test machine that must keep their connection.</param>
/// <param name="FilterForwarded">Also block what the computer forwards for others by normal routing (not WSL 2: its packets never pass these layers).</param>
/// <param name="NeverOutside">Ranges that only mean something inside the tunnel (fake addresses). Closed even if they look like the home network.</param>
/// <param name="SpareRoutes">Routes to nowhere behind the tunnel, for virtual machines (see <see cref="SpareRoutes"/>).</param>
public sealed record BlockRequest(string Program, ulong TunnelLuid, bool AllowLocalNetwork, string[] LabPrograms, bool FilterForwarded, string[] NeverOutside,
    bool SpareRoutes);

[JsonSerializable(typeof(BlockRequest))]
internal sealed partial class BlockJson : JsonSerializerContext;

public enum Layer { ConnectV4, ConnectV6, AcceptV4, AcceptV6, ForwardV4, ForwardV6 }

/// <summary>One condition of a filter. Several conditions on the same field mean "or", different fields mean "and".</summary>
public abstract record Match
{
    public sealed record Loopback : Match;
    public sealed record ProgramPath(string Path) : Match;
    public sealed record LocalInterface(ulong Luid) : Match;      // connect and accept: the adapter used. forward: where the packet came in
    public sealed record ForwardInterface(ulong Luid) : Match;    // forward only: the adapter it would leave through
    public sealed record Protocol(byte Number) : Match;
    public sealed record LocalPort(ushort Port) : Match;          // for ICMP this field is the type
    public sealed record RemotePort(ushort Port) : Match;         // for ICMP this field is the code
    public sealed record RemoteNetwork(IPNetwork Network) : Match;
    public sealed record DestinationNetwork(IPNetwork Network) : Match;   // forward only
}

/// <summary>A filter without any Windows types. Weight 0 to 15, the highest one that matches decides.</summary>
public sealed record FilterSpec(string Name, Layer Layer, byte Weight, bool Permit, params Match[] Matches)
{
    /// <summary>The same filter has the same key on every computer and in every run: this is how leftovers are found.</summary>
    public Guid Key => new(SHA256.HashData(Encoding.UTF8.GetBytes($"OnionHop block 1|{Name}|{Layer}")).AsSpan(0, 16));
}

/// <summary>Pure function from request to filters.</summary>
public static class BlockPlan
{
    private const byte Udp = 17, IcmpV6 = 58;

    private static readonly Layer[] Outgoing = [Layer.ConnectV4, Layer.ConnectV6];
    private static readonly Layer[] BothWays = [Layer.ConnectV4, Layer.ConnectV6, Layer.AcceptV4, Layer.AcceptV6];
    private static readonly Layer[] Forwarded = [Layer.ForwardV4, Layer.ForwardV6];

    private static readonly IPNetwork[] HomeV4 = Networks("10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "169.254.0.0/16",
        "224.0.0.0/24", "239.255.0.0/16", "255.255.255.255/32");
    private static readonly IPNetwork[] HomeV6 = Networks("fe80::/10", "fc00::/7", "ff02::/16", "ff05::/16");

    public static IReadOnlyList<FilterSpec> Build(BlockRequest request)
    {
        var filters = new List<FilterSpec>();

        foreach (var layer in BothWays)
        {
            filters.Add(new("loopback", layer, 15, true, new Match.Loopback()));
            filters.Add(new("tunnel program", layer, 14, true, new Match.ProgramPath(request.Program)));
            for (var i = 0; i < request.LabPrograms.Length; i++)
            {
                filters.Add(new($"LAB ONLY program {i}", layer, 14, true, new Match.ProgramPath(request.LabPrograms[i])));
            }

            if (request.TunnelLuid != 0)
            {
                filters.Add(new("tunnel adapter", layer, 13, true, new Match.LocalInterface(request.TunnelLuid)));
            }
        }

        AddAddressAssignment(filters);

        if (request.AllowLocalNetwork)
        {
            foreach (var layer in Outgoing)
            {
                // Without this every program could ask the router's DNS server for names.
                filters.Add(new("home network: no port 53", layer, 11, false, new Match.RemotePort(53)));
                filters.Add(new("home network: no port 853", layer, 11, false, new Match.RemotePort(853)));
            }

            foreach (var text in request.NeverOutside)
            {
                var network = IPNetwork.Parse(text);
                var layer = network.BaseAddress.AddressFamily == AddressFamily.InterNetwork ? Layer.ConnectV4 : Layer.ConnectV6;
                filters.Add(new($"home network: not {text}", layer, 11, false, new Match.RemoteNetwork(network)));
            }

            foreach (var layer in BothWays)
            {
                filters.Add(new("home network", layer, 10, true, [.. Home(layer).Select(n => new Match.RemoteNetwork(n))]));
            }
        }

        foreach (var layer in BothWays)
        {
            filters.Add(new("everything else", layer, 0, false));
        }

        if (request.FilterForwarded)
        {
            foreach (var layer in Forwarded)
            {
                if (request.TunnelLuid != 0)
                {
                    filters.Add(new("forwarded into the tunnel", layer, 13, true, new Match.ForwardInterface(request.TunnelLuid)));
                    filters.Add(new("forwarded out of the tunnel", layer, 13, true, new Match.LocalInterface(request.TunnelLuid)));
                }

                if (request.AllowLocalNetwork)
                {
                    filters.Add(new("forwarded home network", layer, 10, true, [.. Home(layer).Select(n => new Match.DestinationNetwork(n))]));
                }

                filters.Add(new("everything else forwarded", layer, 0, false));
            }
        }

        return filters;
    }

    /// <summary>DHCP and neighbour discovery: without them the computer loses its address while the block is on.</summary>
    private static void AddAddressAssignment(List<FilterSpec> filters)
    {
        foreach (var layer in (Layer[])[Layer.ConnectV4, Layer.AcceptV4])
        {
            filters.Add(new("DHCP", layer, 12, true, new Match.Protocol(Udp), new Match.LocalPort(68), new Match.RemotePort(67)));
        }

        foreach (var layer in (Layer[])[Layer.ConnectV6, Layer.AcceptV6])
        {
            filters.Add(new("DHCPv6", layer, 12, true, new Match.Protocol(Udp), new Match.LocalPort(546), new Match.RemotePort(547)));
        }

        // 133 router solicitation, 134 router advertisement, 135 and 136 neighbour discovery, 137 redirect.
        AddIcmpV6(filters, 133, Layer.ConnectV6);
        AddIcmpV6(filters, 134, Layer.AcceptV6);
        AddIcmpV6(filters, 135, Layer.ConnectV6, Layer.AcceptV6);
        AddIcmpV6(filters, 136, Layer.ConnectV6, Layer.AcceptV6);
        AddIcmpV6(filters, 137, Layer.AcceptV6);
    }

    private static void AddIcmpV6(List<FilterSpec> filters, ushort type, params Layer[] layers)
    {
        foreach (var layer in layers)
        {
            filters.Add(new($"neighbour discovery {type}", layer, 12, true,
                new Match.Protocol(IcmpV6), new Match.LocalPort(type), new Match.RemotePort(0)));
        }
    }

    private static IPNetwork[] Home(Layer layer) => layer is Layer.ConnectV4 or Layer.AcceptV4 or Layer.ForwardV4 ? HomeV4 : HomeV6;

    private static IPNetwork[] Networks(params string[] text) => [.. text.Select(IPNetwork.Parse)];
}
