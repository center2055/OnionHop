namespace OnionHop.Helper;

/// <summary>Everything that is different on each system.</summary>
/// <param name="Computer">The tunnel program, its files and its settings.</param>
/// <param name="Block">What keeps the rest from the internet.</param>
/// <param name="Programs">The programs of others.</param>
/// <param name="Firewall">Null: this system has no Tor-only mode.</param>
/// <param name="Time">For the time limits.</param>
internal sealed record SystemParts(IComputer Computer, IBlock Block, IPrograms Programs, ITorOnlyFirewall? Firewall, TimeProvider Time);
