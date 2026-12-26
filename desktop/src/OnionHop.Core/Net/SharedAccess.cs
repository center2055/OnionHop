using System.Collections.Immutable;
using System.Net;
using OnionHop.Core.Connecting;

namespace OnionHop.Core.Net;

/// <summary>What the user's wish to share Tor means for the ports: where they are open, what is shown, and for whom.</summary>
/// <param name="ListenOn">Where the ports of Tor and of the HTTP proxy are opened. Tor opens its port there itself, so that every device gets routes of its own (#85, #89).</param>
/// <param name="Shown">What people type into their other devices.</param>
/// <param name="ForEverybody">Not only for devices at home.</param>
internal sealed record SharedAccess(ImmutableArray<IPAddress> ListenOn, ImmutableArray<IPAddress> Shown, bool ForEverybody)
{
    /// <exception cref="ReasonException">
    /// This computer does not have the address any more. To go on without it, or on all addresses, is not what the user
    /// asked for (#89).
    /// </exception>
    public static SharedAccess For(LanShare? share, IReadOnlyCollection<NetworkCard> cards)
    {
        if (share is null) return new SharedAccess([IPAddress.Loopback], [], ForEverybody: false);
        if (share.OnlyOn is not { } only)
        {
            return new SharedAccess([IPAddress.Any], [.. LanAddressFinder.Find(cards).Select(found => found.Address)], ForEverybody: false);
        }

        if (LanAddressFinder.Named(cards, only.ToString()) is null) throw new ReasonException(new Reason(ReasonCode.ShareAddressGone));

        // Who picks an address outside of the home network, such as that of a server, wants just that.
        return new SharedAccess([IPAddress.Loopback, only], [only], ForEverybody: !HomeNetwork.IsPrivate(only));
    }

    /// <summary>On all addresses only for devices at home. Otherwise a server on the internet would be a proxy for the whole world.</summary>
    public bool MayConnect(IPAddress device) => ForEverybody || HomeNetwork.IsAtHome(device);
}
