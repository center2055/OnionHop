using System.Collections.Immutable;
using System.Globalization;
using OnionHop.Core.Computer;
using OnionHop.Core.Covering;
using OnionHop.Platform.Proxy;

namespace OnionHop.Platform.Windows;

/// <summary>
/// The proxy of the user in Windows. Programs that follow it are Edge, Chrome, Firefox and most others with a window. Each
/// VPN and dial-up connection has its own, and while one of them is on, only that one counts.
/// </summary>
internal sealed class WindowsProxyStore(IWinInet windows) : IProxyStore
{
    /// <summary>The part for all networks without a setting of their own. No connection can have an empty name.</summary>
    private const string AllOthers = "";

    private const string Server = "server";
    private const string Bypass = "bypass";
    private const string AutoConfigUrl = "auto config url";
    private const string Flags = "flags";

    private const ProxyFlags Manual = ProxyFlags.Direct | ProxyFlags.Server;

    /// <summary>Only this computer. A pattern such as 10.* would also fit names of websites, and they would open without Tor.</summary>
    private const string ThisComputer = "localhost;127.0.0.1;[::1]";

    public string Name => "Windows";

    public Task<ImmutableArray<ProxyValue>?> ReadAsync(CancellationToken cancel)
    {
        // Two can have the same name, one for this user and one for all. Windows keeps one proxy for both.
        string[] parts = [AllOthers, .. windows.ListDialUps().Distinct()];
        return Task.FromResult<ImmutableArray<ProxyValue>?>([.. parts.SelectMany(part => ToValues(part, windows.Read(ToDialUp(part))))]);
    }

    /// <summary>
    /// For Windows "socks" means the old version 4. Edge and Chrome then look up names themselves, outside Tor, and with all
    /// three entries they do so for each WebSocket. So the SOCKS port is named only if there is nothing else.
    /// </summary>
    public ImmutableArray<ProxyValue> With(ImmutableArray<ProxyValue> now, int socksPort, int? httpPort)
    {
        var server = httpPort is null ? $"socks=127.0.0.1:{socksPort}" : $"http=127.0.0.1:{httpPort};https=127.0.0.1:{httpPort}";
        return Change(now, proxy => proxy with { Flags = Manual, Server = server, Bypass = ThisComputer });
    }

    public ImmutableArray<ProxyValue> Without(ImmutableArray<ProxyValue> now) =>
        Change(now, proxy => proxy with { Flags = proxy.Flags & ~ProxyFlags.Server, Server = null, Bypass = null });

    public ImmutableArray<ProxyValue> WithoutSearch(ImmutableArray<ProxyValue> now) =>
        Change(now, proxy => proxy.Flags.HasFlag(ProxyFlags.AutoDetect) ? proxy with { Flags = proxy.Flags & ~ProxyFlags.AutoDetect | ProxyFlags.Direct } : proxy);

    public ImmutableArray<ProxyState> Describe(ImmutableArray<ProxyValue> values) => [.. ByPart(values).Select(part => Describe(ToProxy(part)))];

    public Task WriteAsync(ImmutableArray<ProxyValue> values, CancellationToken cancel)
    {
        // Windows takes all four together, so those that stay as they are go along.
        foreach (var part in ByPart(values))
        {
            var changed = ToValues(part.Key, windows.Read(ToDialUp(part.Key))).Select(old => part.FirstOrDefault(value => value.Name == old.Name) ?? old);
            windows.Write(ToDialUp(part.Key), ToProxy(changed));
        }

        windows.Notify();
        return Task.CompletedTask;
    }

    private static ProxyState Describe(ConnectionProxy proxy)
    {
        var automatic = proxy.Flags.HasFlag(ProxyFlags.AutoConfigUrl) ? proxy.AutoConfigUrl : null;
        if (!proxy.Flags.HasFlag(ProxyFlags.Server) || proxy.Server is null) return new ProxyState(null, null, automatic);

        // Windows searches for a proxy in the network first and takes the one that is set only if there is none.
        if (proxy.Flags.HasFlag(ProxyFlags.AutoDetect)) automatic ??= SystemProxyGuard.Searched;

        var servers = proxy.Server.Split([';', ' '], StringSplitOptions.RemoveEmptyEntries);
        var plain = servers.FirstOrDefault(server => !server.Contains('='));
        var http = Of("http") ?? plain;
        var https = Of("https") ?? plain;
        return new ProxyState(http == https ? http : $"{http} {https}", Of("socks"), automatic);

        string? Of(string scheme) => servers.FirstOrDefault(server => server.StartsWith(scheme + "=", StringComparison.OrdinalIgnoreCase))?[(scheme.Length + 1)..];
    }

    private static ImmutableArray<ProxyValue> Change(ImmutableArray<ProxyValue> now, Func<ConnectionProxy, ConnectionProxy> change) =>
        [.. ByPart(now).SelectMany(part => ToValues(part.Key, change(ToProxy(part))))];

    private static IEnumerable<IGrouping<string, ProxyValue>> ByPart(ImmutableArray<ProxyValue> values) => values.GroupBy(value => value.Part);

    private static string? ToDialUp(string part) => part == AllOthers ? null : part;

    private static ImmutableArray<ProxyValue> ToValues(string part, ConnectionProxy proxy) =>
    [
        new(part, Server, proxy.Server),
        new(part, Bypass, proxy.Bypass),
        new(part, AutoConfigUrl, proxy.AutoConfigUrl),
        new(part, Flags, ((int)proxy.Flags).ToString(CultureInfo.InvariantCulture)),
    ];

    private static ConnectionProxy ToProxy(IEnumerable<ProxyValue> values)
    {
        var byName = values.ToDictionary(value => value.Name, value => value.Value);
        return new ConnectionProxy((ProxyFlags)int.Parse(byName[Flags]!, CultureInfo.InvariantCulture), byName[Server], byName[Bypass], byName[AutoConfigUrl]);
    }
}
