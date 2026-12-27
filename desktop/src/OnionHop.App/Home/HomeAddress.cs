using OnionHop.App.Languages;
using OnionHop.Core.Connecting;

namespace OnionHop.App.Home;

/// <summary>
/// The card with the address. It is hidden until somebody clicks, and the own address is only looked up after a click:
/// while OnionHop is off, nothing goes out by itself (3.13).
/// </summary>
internal static class HomeAddress
{
    /// <summary>Not while everything is changing: the answer would be wrong before it is there.</summary>
    public static bool CanAsk(HomeCase home) => !home.Facts.Address.IsLooking && home.State switch
    {
        ConnectionState.Connected => home.Facts.News != RouteNews.Taken,
        ConnectionState.Off or ConnectionState.Failed => !home.HasNoInternet && !home.IsBlocked,
        _ => false,
    };

    public static AddressView Of(HomeCase home, Texts texts)
    {
        var (facts, isOwn, isOpen) = (home.Facts.Address, !home.IsOn, home.Facts.Address.IsOpen);
        var (show, tip) = (texts["address.show"], isOwn ? texts["address.askTip"] : null);
        if (facts.IsLooking || (home.IsOn && home.Facts.News == RouteNews.Taken)) return new AddressView(texts["address.looking"], null, "", show);
        if (home.HasNoInternet) return new AddressView(texts["address.none"], null, "", show);
        if (!CanAsk(home)) return new AddressView(texts["address.wait"], null, "", show);
        if (isOpen && facts.HasFailed) return new AddressView(texts["address.unknown"], null, texts[isOwn ? "address.ask" : "address.showExit"], show, CanAsk: true, tip);
        return isOpen && (facts.Found ?? $"{(home.State as ConnectionState.Connected)?.Exit?.Address}") is { Length: > 0 } found
            ? new AddressView(null, found, texts[isOwn ? "address.own" : "address.exit"], texts["address.hide"], CanAsk: true)
            : new AddressView(null, null, texts[isOwn ? "address.ask" : "address.showExit"], show, CanAsk: true, tip);
    }
}
