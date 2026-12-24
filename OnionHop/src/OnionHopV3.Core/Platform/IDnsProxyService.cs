using System;

namespace OnionHopV3.Core.Platform;

internal interface IDnsProxyService
{
    // When routeAllDns is true, every DNS query on the system is routed to the Tor DNS
    // resolver (full DNS-over-Tor leak protection); otherwise only the .onion namespace is.
    bool Enable(string nameServerAddress, bool routeAllDns, Action<string> log);
    void Disable(Action<string> log);

    /// <summary>
    /// Whether an earlier session, ended by a crash or a power cut, left a rule that sends all lookups to
    /// a Tor that no longer runs. Only Windows keeps the rule beyond the session.
    /// </summary>
    bool IsRuleLeftOver() => false;
}
