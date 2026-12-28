using OnionHop.Tunnel;

namespace OnionHop.Helper;

/// <summary>
/// The firewall of Windows as far as Tor-only mode needs it. A call that fails throws an <see cref="IOException"/> or
/// <see cref="UnauthorizedAccessException"/>.
/// </summary>
internal interface ITorOnlyFirewall
{
    /// <summary>Asked again and again, so this takes only a moment.</summary>
    TorOnlyState TorOnly { get; }

    /// <summary>What 3.13 or V4 has written down at the start of the mode. Null: nothing, or something that not only administrators can have written.</summary>
    string? ReadRecord();

    /// <param name="text">Null: the mode is over.</param>
    void WriteRecord(string? text);

    Task<FirewallRules> AskAsync(CancellationToken cancel);

    /// <summary>Puts rules for these programs, and for what a computer needs in its own network, in the place of all rules of the mode.</summary>
    Task AllowAsync(IReadOnlyList<string> programs);

    /// <summary>What a tunnel needs beside them: its adapter, and the programs of this version if another one has made the rules.</summary>
    Task AllowTunnelAsync(IReadOnlyList<string> programs, string adapter, CancellationToken cancel);

    /// <summary>Switches rules of others. One that is gone by now is left out.</summary>
    Task SwitchAsync(IReadOnlyList<string> rules, bool on);

    /// <summary>Nothing gets out any more without a rule, in every kind of network. Fails if Windows still lets it.</summary>
    Task CloseAsync();

    /// <summary>Takes away the rules of the mode and puts this back in every kind of network.</summary>
    /// <param name="outbound">What was there before, by the name of the network. Allow where nothing is known.</param>
    Task OpenAsync(IReadOnlyDictionary<string, string> outbound);

    Task<bool> HasRulesOfModeAsync();
}

/// <summary>What stands in the firewall.</summary>
/// <param name="Outbound">What happens to connections without a rule: Allow, Block or NotConfigured, for Domain, Private and Public.</param>
/// <param name="SwitchedOff">Where the firewall does nothing at all.</param>
/// <param name="LetOut">The rules of others that let something out, by their names inside of Windows.</param>
internal sealed record FirewallRules(IReadOnlyDictionary<string, string> Outbound, IReadOnlyList<string> SwitchedOff, IReadOnlyList<string> LetOut);
