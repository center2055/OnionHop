using System.ComponentModel;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace OnionHop.Lab.Block;

/// <summary>
/// Routes to nowhere behind the tunnel. WSL 2 and other virtual machines behind Windows' NAT do not pass the filters of
/// <see cref="BlockPlan"/>, they only follow the routing table: without the tunnel they would use the real adapter again.
/// Two halves of the internet on the loopback adapter win against the default route of the real adapter, whatever its
/// metric is, and lose against the quarters that the tunnel program sets (its "route_address"). The tunnel program itself
/// binds to the real adapter and does not see them. Like the filters they are gone after a restart of Windows.
/// Do not give them a next hop: with 127.0.0.1 as next hop both test machines stayed cut off for good (run 5).
/// </summary>
public static unsafe partial class SpareRoutes
{
    private const int RowSize = 104, LuidAt = 0, PrefixAt = 12, PrefixLengthAt = 40, NextHopAt = 44, MetricAt = 84, ProtocolAt = 88;   // MIB_IPFORWARD_ROW2
    private const uint AlreadyExists = 5010, NotFound = 1168, ProtocolLocal = 2;

    private static readonly IPNetwork[] Halves = [.. ((string[])["0.0.0.0/1", "128.0.0.0/1", "::/1", "8000::/1"]).Select(IPNetwork.Parse)];

    /// <summary>Windows has these on the loopback adapter by itself, but takes them away together with the halves that end there.</summary>
    private static readonly IPNetwork[] Broadcasts = [IPNetwork.Parse("127.255.255.255/32"), IPNetwork.Parse("255.255.255.255/32")];

    public static int Count => Halves.Length;

    public static void Add()
    {
        foreach (var half in Halves) { Create(half, 1, null); }
    }

    /// <summary>Goes by what is in the table and not by what we once wrote: a route that was changed on the way must not stay.</summary>
    public static void Remove()
    {
        if (ForEachOwn(row => Check(DeleteIpForwardEntry2(row), NotFound, "remove a spare route")) == 0) { return; }
        foreach (var broadcast in Broadcasts) { Create(broadcast, 256, ProtocolLocal); }
    }

    /// <summary>How many of them are there right now.</summary>
    public static int Read() => ForEachOwn(_ => { });

    private delegate void RowAction(byte* row);

    private static int ForEachOwn(RowAction action)
    {
        var v4Luid = Loopback(true);
        var v6Luid = Loopback(false);
        byte* table;
        Check(GetIpForwardTable2(0, &table), 0, "read the routing table");
        try
        {
            var found = 0;
            for (var i = 0u; i < *(uint*)table; i++)
            {
                var row = table + 8 + i * RowSize;
                var v4 = *(ushort*)(row + PrefixAt) == 2;
                var prefix = new IPAddress(new ReadOnlySpan<byte>(row + PrefixAt + (v4 ? 4 : 8), v4 ? 4 : 16));
                if (*(ulong*)(row + LuidAt) != (v4 ? v4Luid : v6Luid) || !Halves.Any(h => h.PrefixLength == row[PrefixLengthAt] && h.BaseAddress.Equals(prefix))) { continue; }
                action(row);
                found++;
            }

            return found;
        }
        finally
        {
            FreeMibTable(table);
        }
    }

    private static void Create(IPNetwork network, uint metric, uint? protocol)
    {
        var row = stackalloc byte[RowSize];
        InitializeIpForwardEntry(row);
        var bytes = network.BaseAddress.GetAddressBytes();
        var v4 = bytes.Length == 4;
        *(ulong*)(row + LuidAt) = Loopback(v4);
        *(ushort*)(row + PrefixAt) = (ushort)(v4 ? 2 : 23);    // SOCKADDR_INET: family, port, then the address at 4 (IPv4) or 8 (IPv6)
        bytes.CopyTo(new Span<byte>(row + PrefixAt + (v4 ? 4 : 8), bytes.Length));
        row[PrefixLengthAt] = (byte)network.PrefixLength;
        *(ushort*)(row + NextHopAt) = (ushort)(v4 ? 2 : 23);   // an empty next hop means "on this adapter"
        *(uint*)(row + MetricAt) = metric;
        if (protocol is { } value) { *(uint*)(row + ProtocolAt) = value; }
        Check(CreateIpForwardEntry2(row), AlreadyExists, $"add the route {network}");
    }

    private static ulong Loopback(bool v4)
    {
        ulong luid;
        Check(ConvertInterfaceIndexToLuid((uint)(v4 ? NetworkInterface.LoopbackInterfaceIndex : NetworkInterface.IPv6LoopbackInterfaceIndex), &luid), 0, "find the loopback adapter");
        return luid;
    }

    private static void Check(uint error, uint fine, string what)
    {
        if (error != 0 && error != fine) { throw new Win32Exception((int)error, $"Could not {what}: error {error}."); }
    }

    [LibraryImport("iphlpapi.dll")] private static partial void InitializeIpForwardEntry(byte* row);
    [LibraryImport("iphlpapi.dll")] private static partial uint CreateIpForwardEntry2(byte* row);
    [LibraryImport("iphlpapi.dll")] private static partial uint DeleteIpForwardEntry2(byte* row);
    [LibraryImport("iphlpapi.dll")] private static partial uint GetIpForwardTable2(ushort family, byte** table);
    [LibraryImport("iphlpapi.dll")] private static partial void FreeMibTable(void* table);
    [LibraryImport("iphlpapi.dll")] private static partial uint ConvertInterfaceIndexToLuid(uint index, ulong* luid);
}
