using System.Collections.Immutable;
using OnionHop.Core.Computer;

namespace OnionHop.Platform.Proxy;

/// <summary>
/// One setting that has to do with the proxy, in the words of the system. The part is what can have a proxy of its own,
/// such as a network service. Null: it is not set.
/// </summary>
internal sealed record ProxyValue(string Part, string Name, string? Value);

/// <summary>
/// One place where a system keeps its proxy. All of them are lists of names with values, so that everything that has to be
/// right about them is written only once, in <see cref="SystemProxy"/>.
/// </summary>
internal interface IProxyStore
{
    /// <summary>Stands in the note on the disk.</summary>
    string Name { get; }

    /// <summary>
    /// Every setting that decides about the proxy, part by part, and the one that switches it on is the last of its part.
    /// Null: this computer does not have this place.
    /// </summary>
    Task<ImmutableArray<ProxyValue>?> ReadAsync(CancellationToken cancel);

    /// <summary>The same settings with a proxy on this computer. Without a port for HTTP only SOCKS is set.</summary>
    ImmutableArray<ProxyValue> With(ImmutableArray<ProxyValue> now, int socksPort, int? httpPort);

    /// <summary>The same settings with the proxy switched off.</summary>
    ImmutableArray<ProxyValue> Without(ImmutableArray<ProxyValue> now);

    /// <summary>The same settings without a search for a proxy in the network. Only a fresh Windows searches.</summary>
    ImmutableArray<ProxyValue> WithoutSearch(ImmutableArray<ProxyValue> now) => now;

    /// <summary>Each part in short.</summary>
    ImmutableArray<ProxyState> Describe(ImmutableArray<ProxyValue> values);

    /// <summary>Writes these settings in this order and tells the programs that are running.</summary>
    /// <exception cref="IOException">The system refused it. The message is for the log.</exception>
    Task WriteAsync(ImmutableArray<ProxyValue> values, CancellationToken cancel);
}
