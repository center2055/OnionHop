using OnionHop.Core.Computer;
using OnionHop.Core.Engines;

namespace OnionHop.Core.Connecting;

/// <summary>Everything a connection needs from outside.</summary>
public sealed record ConnectionParts(
    ITorEngine Engine,
    ISystemProxy SystemProxy,
    // Whether real data comes through these ports. Null: it does (#98).
    Func<LocalPorts, CancellationToken, Task<Reason?>> CheckTraffic,
    TimeProvider Time,
    // Takes any text and cleans it. Never fails, because it is also called while everything is being undone.
    Action<string> Log);
