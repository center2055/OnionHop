using System.Collections.Immutable;
using OnionHop.Core.Computer;
using OnionHop.Platform.Proxy;
using OnionHop.Platform.Windows;

namespace OnionHop.Tests.Platform;

/// <summary>A Windows with a VPN connection, which has a proxy setting of its own.</summary>
internal sealed class FakeWindows : FakeDesktop, IWinInet
{
    private const string Vpn = "Company VPN";

    /// <summary>How a fresh Windows has it.</summary>
    private static readonly ConnectionProxy Fresh = new(ProxyFlags.Direct | ProxyFlags.AutoDetect, null, null, null);

    private readonly SortedDictionary<string, ConnectionProxy> _connections = new(StringComparer.OrdinalIgnoreCase) { [""] = Fresh, [Vpn] = Fresh };
    private string _seen = "";

    public override string Settings => string.Join('\n', _connections.Select(connection => $"{connection.Key}: {connection.Value}"));

    public override string SeenByPrograms => _seen == "" ? Settings : _seen;

    internal override IProxyStore Store => new WindowsProxyStore(this);

    public bool HasVpn { get; set; } = true;

    /// <summary>All users of this computer have a connection with the same name as this one. Windows then names it twice.</summary>
    public bool HasVpnForAllToo { get; set; }

    public ConnectionProxy ForVpn => _connections[Vpn];

    public ConnectionProxy ForOthers => _connections[""];

    public override void SetByHand(ProxyState proxy)
    {
        var server = proxy.Http is null ? proxy.Socks is null ? null : $"socks={proxy.Socks}"
            : proxy.Socks is null ? proxy.Http : $"http={proxy.Http};https={proxy.Http};socks={proxy.Socks}";
        var flags = ProxyFlags.Direct | (server is null ? 0 : ProxyFlags.Server) | (proxy.AutoConfigUrl is null ? 0 : ProxyFlags.AutoConfigUrl);

        // The page of Windows only switches off and keeps the addresses.
        foreach (var name in _connections.Keys.ToList())
        {
            _connections[name] = new ConnectionProxy(flags, server ?? _connections[name].Server, "*.company.example;<local>", proxy.AutoConfigUrl ?? _connections[name].AutoConfigUrl);
        }

        _seen = Settings;
    }

    public ImmutableArray<string> ListDialUps() => HasVpnForAllToo ? [Vpn, Vpn.ToUpperInvariant()] : HasVpn ? [Vpn] : [];

    public ConnectionProxy Read(string? dialUp) => _connections[dialUp ?? ""];

    public void Write(string? dialUp, ConnectionProxy proxy)
    {
        Changing();
        if (_seen == "") _seen = Settings;
        _connections[dialUp ?? ""] = proxy;
    }

    public void Notify() => _seen = Settings;
}
