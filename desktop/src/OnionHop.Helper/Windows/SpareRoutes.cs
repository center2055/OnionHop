using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace OnionHop.Helper.Windows;

/// <summary>
/// Routes to nowhere behind the tunnel. WSL 2 and other machines behind Windows' own router never pass the filters of
/// <see cref="BlockPlan"/>, they only follow the list of routes: without the tunnel they would use the real adapter again.
/// Two halves of the internet on the loopback adapter win against the route of the real adapter, whatever its metric is, and
/// lose against the quarters of the tunnel. The tunnel program ties itself to the real adapter and does not see them. Like
/// the filters they are gone after a restart of Windows.
/// </summary>
[SupportedOSPlatform("windows")]
internal static unsafe partial class SpareRoutes
{
    /// <summary>MIB_IPFORWARD_ROW2.</summary>
    private const int RowSize = 104, AdapterAt = 0, NetworkAt = 12, LengthAt = 40, NextHopAt = 44, MetricAt = 84, ProtocolAt = 88;

    /// <summary>MIB_IPINTERFACE_ROW, with room to spare.</summary>
    private const int AdapterRowSize = 256, FamilyAt = 0, NumberAt = 8;

    private const ushort Ipv4 = 2, Ipv6 = 23;
    private const uint NotFound = 1168, AlreadyExists = 5010, ProtocolLocal = 2;

    private static IReadOnlyList<IPNetwork> Halves { get; } = [IPNetwork.Parse("0.0.0.0/1"), IPNetwork.Parse("128.0.0.0/1"), IPNetwork.Parse("::/1"), IPNetwork.Parse("8000::/1")];

    /// <summary>Windows has these on the loopback adapter by itself, but takes them away together with the halves that end there.</summary>
    private static IReadOnlyList<IPNetwork> Broadcasts { get; } = [IPNetwork.Parse("127.255.255.255/32"), IPNetwork.Parse("255.255.255.255/32")];

    public static void Add()
    {
        foreach (var half in Wanted()) Create(half, 1, null);
    }

    /// <summary>Also a half whose other values somebody has changed.</summary>
    public static void Remove()
    {
        if (ForEachOwn(row => Check(DeleteIpForwardEntry2(row), "remove a spare route", NotFound)).Count == 0) return;
        foreach (var broadcast in Broadcasts) Create(broadcast, 256, ProtocolLocal);
    }

    /// <summary>What is wrong with them.</summary>
    public static IEnumerable<string> Problems(bool areWanted)
    {
        var found = ForEachOwn(_ => { });
        var wanted = areWanted ? Wanted() : [];
        return [.. wanted.Except(found).Select(route => $"The spare route {route} is missing."), .. found.Except(wanted).Select(route => $"The spare route {route} is still there.")];
    }

    private delegate void RowAction(byte* row);

    private static List<IPNetwork> ForEachOwn(RowAction action)
    {
        var loopback = Loopback();
        byte* table;
        Check(GetIpForwardTable2(0, &table), "read the routes");
        try
        {
            var found = new List<IPNetwork>();
            for (var i = 0u; i < *(uint*)table; i++)
            {
                var row = table + 8 + (i * RowSize);
                if (*(ulong*)(row + AdapterAt) != loopback || Halves.FirstOrDefault(half => IsTo(half, row)) is not { PrefixLength: > 0 } own) continue;
                action(row);
                found.Add(own);
            }

            return found;
        }
        finally
        {
            FreeMibTable(table);
        }
    }

    private static bool IsTo(IPNetwork network, byte* row)
    {
        var address = network.BaseAddress.GetAddressBytes();
        return *(ushort*)(row + NetworkAt) == FamilyOf(address)
            && row[LengthAt] == network.PrefixLength
            && new ReadOnlySpan<byte>(row + NetworkAt + StartOf(address), address.Length).SequenceEqual(address);
    }

    /// <summary>
    /// Without a next hop, which means "on this adapter". With this computer itself as the next hop, machines stayed cut off
    /// for good (E2).
    /// </summary>
    private static void Create(IPNetwork network, uint metric, uint? protocol)
    {
        var row = stackalloc byte[RowSize];
        InitializeIpForwardEntry(row);
        var address = network.BaseAddress.GetAddressBytes();
        *(ulong*)(row + AdapterAt) = Loopback();
        *(ushort*)(row + NetworkAt) = FamilyOf(address);
        address.CopyTo(new Span<byte>(row + NetworkAt + StartOf(address), address.Length));
        row[LengthAt] = (byte)network.PrefixLength;
        *(ushort*)(row + NextHopAt) = FamilyOf(address);
        *(uint*)(row + MetricAt) = metric;
        if (protocol is { } value) *(uint*)(row + ProtocolAt) = value;
        Check(CreateIpForwardEntry2(row), $"add the route {network}", AlreadyExists);
    }

    /// <summary>A computer can have no IPv6 at all, and then there is nothing to close.</summary>
    private static IEnumerable<IPNetwork> Wanted()
    {
        var hasIpv6 = HasIpv6();
        return Halves.Where(half => hasIpv6 || half.BaseAddress.GetAddressBytes().Length == 4);
    }

    private static bool HasIpv6()
    {
        var row = stackalloc byte[AdapterRowSize];
        InitializeIpInterfaceEntry(row);
        *(ushort*)(row + FamilyAt) = Ipv6;
        *(ulong*)(row + NumberAt) = Loopback();
        return GetIpInterfaceEntry(row) == 0;
    }

    /// <summary>It is the same one for IPv4 and IPv6.</summary>
    private static ulong Loopback()
    {
        ulong number;
        Check(ConvertInterfaceIndexToLuid((uint)NetworkInterface.LoopbackInterfaceIndex, &number), "find the loopback adapter");
        return number;
    }

    private static ushort FamilyOf(byte[] address) => address.Length == 4 ? Ipv4 : Ipv6;

    /// <summary>Where the address begins behind the family and the port, and with IPv6 a label.</summary>
    private static int StartOf(byte[] address) => address.Length == 4 ? 4 : 8;

    private static void Check(uint error, string what, uint alsoFine = 0)
    {
        if (error != 0 && error != alsoFine) throw WindowsError.Of(error, what);
    }

    [LibraryImport("iphlpapi.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial void InitializeIpForwardEntry(byte* row);

    [LibraryImport("iphlpapi.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint CreateIpForwardEntry2(byte* row);

    [LibraryImport("iphlpapi.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint DeleteIpForwardEntry2(byte* row);

    [LibraryImport("iphlpapi.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetIpForwardTable2(ushort family, byte** table);

    [LibraryImport("iphlpapi.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial void FreeMibTable(void* table);

    [LibraryImport("iphlpapi.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial void InitializeIpInterfaceEntry(byte* row);

    [LibraryImport("iphlpapi.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetIpInterfaceEntry(byte* row);

    [LibraryImport("iphlpapi.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint ConvertInterfaceIndexToLuid(uint index, ulong* number);
}
