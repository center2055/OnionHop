using OnionHop.Core.Connecting;

namespace OnionHop.Cli;

/// <summary>The connection of this process, and what can be done with it while it stands. Each answer is null if it worked.</summary>
internal sealed record OpenConnection(
    ConnectionService Service,
    Func<CancellationToken, Task<Reason?>> TakeNewRoute,
    // Null as the country: any.
    Func<string?, CancellationToken, Task<Reason?>> ChangeExitCountry,
    Func<bool, CancellationToken, Task<Reason?>> SetSystemProxy,
    // When the service is gone.
    Action Close);
