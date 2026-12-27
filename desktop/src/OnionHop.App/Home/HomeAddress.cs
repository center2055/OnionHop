using OnionHop.App.Languages;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;

namespace OnionHop.App.Home;

/// <summary>
/// The card with the address. It is hidden until somebody clicks. That of the exit comes from the connection, and the own
/// one is only looked up after a click: while OnionHop is off, nothing goes out by itself (3.13).
/// </summary>
internal static class HomeAddress
{
    /// <summary>Not while everything is changing: the answer would be wrong before it is there.</summary>
    public static bool CanAsk(HomeCase home) => home.State switch
    {
        ConnectionState.Connected { Exit: not null } => !home.HidesRelays && !home.IsTunnelAway,
        ConnectionState.Off or ConnectionState.Failed => !home.Facts.Address.IsLooking && !home.HasNoInternet && !home.HasBlock,
        _ => false,
    };

    public static AddressView Of(HomeCase home, Texts texts)
    {
        var (facts, show) = (home.Facts.Address, texts["address.show"]);
        if (home.State is ConnectionState.Connected connected)
        {
            // With ArtiHop every page can come out somewhere else, so any address would be a wrong one soon.
            if (home.HidesRelays) return new AddressView(texts["address.unknown"], null, texts["address.artiHop"], show);

            // The programs do not come out at the exit now, and the own address is not asked for either.
            if (home.IsTunnelAway) return new AddressView(texts["address.wait"], null, "", show);
            if (connected.Exit is not { } exit) return new AddressView(texts["address.looking"], null, "", show);
            return facts.IsOpen
                ? new AddressView(null, $"{exit.Address}", texts["address.exit"], texts["address.hide"], CanAsk: true)
                : new AddressView(null, null, texts["address.showExit"], show, CanAsk: true);
        }

        if (facts.IsLooking) return new AddressView(texts["address.looking"], null, "", show);
        if (home.HasNoInternet) return new AddressView(texts["address.none"], null, "", show);
        if (!CanAsk(home)) return new AddressView(texts["address.wait"], null, "", show);

        var hasProxy = home.Settings.Get(SettingsRegistry.UpstreamType) != UpstreamProxyType.None;
        if (facts is { IsOpen: true, Found: { } found }) return new AddressView(null, found, texts[hasProxy ? "address.ofProxy" : "address.own"], texts["address.hide"], CanAsk: true);
        return new AddressView(facts is { IsOpen: true, HasFailed: true } ? texts["address.unknown"] : null, null, texts[hasProxy ? "address.askProxy" : "address.ask"], show, CanAsk: true, texts["address.askTip"]);
    }
}
