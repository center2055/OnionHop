namespace OnionHop.Core.Bridges;

/// <summary>Where the bridges of a try come from.</summary>
public enum BridgeOrigin
{
    /// <summary>No bridges: the direct way.</summary>
    None,

    Own,

    /// <summary>What Tor itself recommends for the country.</summary>
    TorForCountry,

    /// <summary>The lists that come with OnionHop and are renewed through Tor.</summary>
    Known,
}
