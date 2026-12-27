using OnionHop.Core.Connecting;

namespace OnionHop.Core.Computer;

/// <summary>The proxy setting of the system, which browsers follow.</summary>
public interface ISystemProxy
{
    /// <summary>Null: there is no desktop here, so there is no such setting.</summary>
    Task<ProxyState?> ReadAsync(CancellationToken cancel);

    /// <summary>Notes what is set now and points the system at our ports. Null: it is set and was read back.</summary>
    Task<Reason?> SetAsync(LocalPorts ports, bool socksOnly, CancellationToken cancel);

    /// <summary>
    /// While a tunnel stands the system must not search the network for a proxy: a strange network could name one of its own,
    /// and programs would take it for a device at home, past Tor. Noted like every other change. Null: it does not search.
    /// </summary>
    Task<Reason?> StopSearchAsync(CancellationToken cancel);

    /// <summary>Puts back what was noted. Does nothing if nothing was changed, and fails if it could not be put back.</summary>
    Task RestoreAsync();
}

/// <summary>What the system has set, whoever set it. Hosts with ports, all null without a proxy.</summary>
public sealed record ProxyState(string? Http, string? Socks, string? AutoConfigUrl);
