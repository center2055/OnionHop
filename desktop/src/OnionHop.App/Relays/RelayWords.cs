using OnionHop.App.Home;
using OnionHop.App.Languages;
using OnionHop.Core.Connecting;
using OnionHop.Core.Relays;
using OnionHop.Core.Settings;

namespace OnionHop.App.Relays;

/// <summary>What the sentences of the page Relays depend on.</summary>
/// <param name="Home">The connection and the settings.</param>
/// <param name="End">Which relay is being chosen.</param>
/// <param name="List">The last one.</param>
/// <param name="IsFromNow">The Tor that runs now has told it.</param>
/// <param name="HasFailed">This Tor was asked and gave none.</param>
/// <param name="Now">For the age of the list.</param>
/// <param name="NotTaken">Why the connection goes on without the last change. Null: it does not.</param>
internal sealed record RelayCase(HomeCase Home, RelayEnd End, RelayList List, bool IsFromNow, bool HasFailed, DateTimeOffset Now, ReasonCode? NotTaken)
{
    public bool IsArtiHop => Home.Settings.Get(SettingsRegistry.Engine) == TorEngineKind.ArtiHop;

    /// <summary>A connection stands or is on its way, and hears of every choice.</summary>
    public bool IsRunning => Home.State is not (ConnectionState.Off or ConnectionState.Failed or ConnectionState.Disconnecting);

    /// <summary>Tor may go directly to its first relay. Otherwise the choice of that relay never counts.</summary>
    public bool MayGoDirectly => Home.Settings.Get(SettingsRegistry.Bridges) is not (BridgeUse.Always or BridgeUse.Own) && BridgeKinds.KindOf(Home.Settings.Get(SettingsRegistry.Bridges)) is null;
}

/// <summary>The sentences of the page Relays.</summary>
internal static class RelayWords
{
    /// <summary>Stands where the relays would be.</summary>
    public static string? WhyNoRelays(RelayCase page, RelayPicks picks, Texts texts) => page switch
    {
        { IsArtiHop: true, End: RelayEnd.First } => texts["relays.artiHopFirst"],
        _ when picks.Countries.IsEmpty => texts[page.End == RelayEnd.Exit ? "exit.noHit" : "relays.noHit"],
        { IsArtiHop: true } => texts["relays.artiHop"],
        { List.IsEmpty: true } => texts["relays.noList"],
        _ when picks.Open is null => texts["relays.pick"],
        _ => null,
    };

    /// <summary>The warm line below the lists.</summary>
    public static string Notice(RelayCase page, Texts texts) => page switch
    {
        { NotTaken: { } why, IsRunning: true } => texts.Say("home.notTaken", HomeText.WhyNotTaken(page.Home, why, texts)),
        { End: RelayEnd.First } => texts["relays.bridgeFirst"],
        _ => texts["relays.fixed"],
    };

    /// <summary>What a choice does to the connection, and how old the list is if it does not come from the Tor that runs now.</summary>
    public static string Hint(RelayCase page, Texts texts) => string.Join(' ', new[] { WhatAChoiceDoes(page, texts), HowOld(page, texts) }.Where(sentence => sentence.Length > 0));

    private static string WhatAChoiceDoes(RelayCase page, Texts texts) => page switch
    {
        { IsRunning: false } => "",
        { End: RelayEnd.Exit } => texts["relays.goesOn"],
        { IsArtiHop: false, MayGoDirectly: true } => texts["choice.reconnects"],
        _ => "",
    };

    private static string HowOld(RelayCase page, Texts texts)
    {
        if (page.List.IsEmpty) return "";
        if (page.IsFromNow) return page.HasFailed ? texts["relays.noAnswer"] : "";
        var days = Math.Max(0, (int)(page.Now - page.List.AsOf).TotalDays);
        var age = days == 0 ? texts["relays.fromToday"] : texts.Count("relays.age", days);
        return page switch
        {
            { IsArtiHop: true } => age,
            { HasFailed: true } => $"{age} {texts["relays.noAnswer"]}",
            { Home.IsOn: true } => age,
            _ => $"{age} {texts["relays.renews"]}",
        };
    }
}
