namespace OnionHop.Core.Relays;

/// <summary>One relay of the Tor network that a user can choose.</summary>
/// <param name="Fingerprint">40 capital hexadecimal digits. The name is free to choose, so two relays can have the same.</param>
/// <param name="Name">What its owner calls it.</param>
/// <param name="Country">Two capital letters. An estimate from its address.</param>
/// <param name="Speed">Bytes in a second, as the network estimates them to share out the load.</param>
/// <param name="CanBeExit">It lets traffic out into the internet, and nobody has found it cheating.</param>
/// <param name="CanBeFirst">It is reliable enough to be the first one.</param>
public sealed record Relay(string Fingerprint, string Name, string Country, long Speed, bool CanBeExit, bool CanBeFirst);
