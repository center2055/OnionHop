using System.Net;
using System.Net.Sockets;
using FakeTor.Configuration;
using FakeTor.Scripts;

namespace FakeTor.Network;

internal static class Countries
{
    public const string Unknown = "??";

    /// <summary>The country as Tor knows it. Null if the torrc names no list of addresses or the file is missing.</summary>
    public static string? Find(string address, TorOptions options, IReadOnlyList<TorRelay> relays)
    {
        bool v6 = IPAddress.Parse(address).AddressFamily == AddressFamily.InterNetworkV6;
        if (!File.Exists(options[v6 ? "GeoIPv6File" : "GeoIPFile"]))
            return null;
        return relays.FirstOrDefault(relay => address == (v6 ? relay.AddressV6 : relay.Address))?.Country ?? Unknown;
    }
}
