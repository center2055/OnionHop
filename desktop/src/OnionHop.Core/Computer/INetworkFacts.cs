namespace OnionHop.Core.Computer;

/// <summary>The network this computer is in.</summary>
public interface INetworkFacts
{
    event Action? Changed;

    /// <summary>Null: it cannot be told apart from others, so nothing is remembered for it. This does not mean offline (#43).</summary>
    NetworkKey? Current { get; }

    /// <summary>The ending that names at home have here.</summary>
    string? SearchDomain { get; }
}

/// <summary>Names one network, for the memory of what works there. Says nothing to anybody else.</summary>
public sealed record NetworkKey(string Value);
