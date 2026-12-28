using System.Collections.Immutable;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using OnionHop.Core;
using OnionHop.Core.Computer;

namespace OnionHop.Platform;

/// <summary>What there is to know about one network adapter to recognise the network it is in.</summary>
internal sealed record Adapter(string Name, bool IsUp, bool IsLoopback, IPAddress? Router, ImmutableArray<string> SearchDomains, ImmutableArray<IPAddress> Addresses);

/// <summary>Tells the networks of this computer apart by the address of their router, as 3.x and the Android app do.</summary>
internal sealed class NetworkFacts : INetworkFacts, IDisposable
{
    private readonly Func<IEnumerable<Adapter>> _read;
    private readonly Lock _lock = new();
    private ImmutableArray<Adapter> _adapters;

    public NetworkFacts(Func<IEnumerable<Adapter>> read)
    {
        _read = read;
        _adapters = Outside(read());
        NetworkChange.NetworkAddressChanged += Look;
    }

    public event Action? Changed;

    public NetworkKey? Current => First is { Router: { } router } ? new NetworkKey($"gw:{router}") : null;

    public ImmutableArray<string> SearchDomains => [.. Sorted.SelectMany(adapter => adapter.SearchDomains).Distinct(StringComparer.OrdinalIgnoreCase)];

    private Adapter? First => Sorted.FirstOrDefault();

    /// <summary>The system names the adapter that it likes best first. One without a router says less about the network.</summary>
    private IEnumerable<Adapter> Sorted
    {
        get
        {
            lock (_lock) return _adapters.OrderBy(adapter => adapter.Router is null);
        }
    }

    public static IEnumerable<Adapter> ReadAdapters()
    {
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            Adapter read;
            try
            {
                var properties = adapter.GetIPProperties();
                read = new Adapter(
                    adapter.Name,
                    adapter.OperationalStatus == OperationalStatus.Up,
                    adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback,
                    properties.GatewayAddresses.Select(gateway => gateway.Address).Where(IsRouter).OrderBy(address => address.AddressFamily).FirstOrDefault(),
                    [.. properties.DnsSuffix.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)],
                    [.. properties.UnicastAddresses.Select(unicast => unicast.Address)]);
            }
            catch (NetworkInformationException)
            {
                // It is gone.
                continue;
            }

            yield return read;
        }
    }

    public void Dispose() => NetworkChange.NetworkAddressChanged -= Look;

    /// <summary>The system also tells of our own tunnel, and of every container that starts. Neither changes the network.</summary>
    internal void Look()
    {
        var now = Outside(_read());
        lock (_lock)
        {
            var before = _adapters;

            _adapters = now;
            if (now.Length == before.Length && now.Zip(before).All(pair => AreEqual(pair.First, pair.Second))) return;
        }

        Changed?.Invoke();
    }

    private void Look(object? sender, EventArgs args) => Look();

    private static ImmutableArray<Adapter> Outside(IEnumerable<Adapter> adapters) =>
    [
        .. from adapter in adapters
           where adapter.IsUp && !adapter.IsLoopback && !adapter.Name.StartsWith(Contracts.TunnelAdapter.Name, StringComparison.OrdinalIgnoreCase)
           where adapter.Router is not null || adapter.Addresses.Any(address => address.AddressFamily == AddressFamily.InterNetwork)
           select adapter,
    ];

    /// <summary>
    /// IPv6 addresses do not count: the system takes a new one every day by itself. The endings of names do, because a router
    /// can say them a moment after the address, and the tunnel has to know them.
    /// </summary>
    private static bool AreEqual(Adapter a, Adapter b) =>
        a.Name == b.Name && Equals(a.Router, b.Router) && a.SearchDomains.SequenceEqual(b.SearchDomains)
        && a.Addresses.Where(IsIPv4).SequenceEqual(b.Addresses.Where(IsIPv4));

    private static bool IsRouter(IPAddress address) => !address.Equals(IPAddress.Any) && !address.Equals(IPAddress.IPv6Any);

    private static bool IsIPv4(IPAddress address) => address.AddressFamily == AddressFamily.InterNetwork;
}
