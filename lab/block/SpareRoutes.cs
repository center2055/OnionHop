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
/// </summary>
public static unsafe partial class SpareRoutes
{
    private const int RowSize = 104, LuidAt = 0, PrefixAt = 12, PrefixLengthAt = 40, NextHopAt = 44, MetricAt = 84;   // MIB_IPFORWARD_ROW2
    private const uint AlreadyExists = 5010, NotFound = 1168;

    private static readonly IPNetwork[] Halves = [.. ((string[])["0.0.0.0/1", "128.0.0.0/1", "::/1", "8000::/1"]).Select(IPNetwork.Parse)];

    public static void Add() => ForEach((row, _) => Check(CreateIpForwardEntry2(row), AlreadyExists, "add a spare route"));

    public static void Remove() => ForEach((row, _) => Check(DeleteIpForwardEntry2(row), NotFound, "remove a spare route"));

    /// <summary>The ones that are there right now.</summary>
    public static IReadOnlyList<string> Read()
    {
        var found = new List<string>();
        ForEach((row, network) => { if (GetIpForwardEntry2(row) == 0) { found.Add(network.ToString()); } });
        return found;
    }

    public static int Count => Halves.Length;

    private delegate void RowAction(byte* row, IPNetwork network);

    private static void ForEach(RowAction action)
    {
        var row = stackalloc byte[RowSize];
        foreach (var half in Halves)
        {
            var bytes = half.BaseAddress.GetAddressBytes();
            var v4 = bytes.Length == 4;
            var index = v4 ? NetworkInterface.LoopbackInterfaceIndex : NetworkInterface.IPv6LoopbackInterfaceIndex;
            InitializeIpForwardEntry(row);
            Check(ConvertInterfaceIndexToLuid((uint)index, (ulong*)(row + LuidAt)), 0, "find the loopback adapter");
            var family = (ushort)(v4 ? 2 : 23);
            *(ushort*)(row + PrefixAt) = family;   // SOCKADDR_INET: family, port, then the address at 4 (IPv4) or 8 (IPv6)
            bytes.CopyTo(new Span<byte>(row + PrefixAt + (v4 ? 4 : 8), bytes.Length));
            // A next hop, although the loopback adapter needs none: for a route without one Windows adds a broadcast route
            // (127.255.255.255 and 255.255.255.255), and takes away its own ones of the same name when the route goes.
            *(ushort*)(row + NextHopAt) = family;
            (v4 ? IPAddress.Loopback : IPAddress.IPv6Loopback).GetAddressBytes().CopyTo(new Span<byte>(row + NextHopAt + (v4 ? 4 : 8), bytes.Length));
            row[PrefixLengthAt] = (byte)half.PrefixLength;
            *(uint*)(row + MetricAt) = 1;
            action(row, half);
        }
    }

    private static void Check(uint error, uint fine, string what)
    {
        if (error != 0 && error != fine) { throw new Win32Exception((int)error, $"Could not {what}: error {error}."); }
    }

    [LibraryImport("iphlpapi.dll")] private static partial void InitializeIpForwardEntry(byte* row);
    [LibraryImport("iphlpapi.dll")] private static partial uint CreateIpForwardEntry2(byte* row);
    [LibraryImport("iphlpapi.dll")] private static partial uint DeleteIpForwardEntry2(byte* row);
    [LibraryImport("iphlpapi.dll")] private static partial uint GetIpForwardEntry2(byte* row);
    [LibraryImport("iphlpapi.dll")] private static partial uint ConvertInterfaceIndexToLuid(uint index, ulong* luid);
}
