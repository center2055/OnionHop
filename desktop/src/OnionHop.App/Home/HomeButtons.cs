using System.Collections.Immutable;
using OnionHop.App.Languages;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;

namespace OnionHop.App.Home;

/// <summary>The buttons beside the round one: what helps now. New Identity keeps its place, but only counts while connected.</summary>
internal static class HomeButtons
{
    /// <summary>There is room for two, and more would only be more to read for somebody who is stuck.</summary>
    private const int Most = 2;

    public static ImmutableArray<HomeButton> Of(HomeCase home, Texts texts) =>
        [.. Steps(home, texts).Select(button => button.Action == home.Facts.Copied ? button with { Done = texts["button.copied"] } : button)];

    private static ImmutableArray<HomeButton> Steps(HomeCase home, Texts texts) => home switch
    {
        { AsksFirst: true } => [new HomeButton(HomeAction.ConnectAnyway, texts["button.anyway"], IsNext: true)],
        { Failure: { } failure } => AfterFailure(home, failure, texts),
        { HasLeftovers: true, HasBlock: false } => [Repair(texts)],
        { HasBlock: true, IsWorking: false, State: not ConnectionState.Disconnecting } => home.State is ConnectionState.Reconnecting { NextTry: not null } ? [Release(texts), Of(NextStep.OtherWay, home, texts)] : [Release(texts)],
        { State: ConnectionState.Reconnecting { NextTry: not null } } => [Of(NextStep.OtherWay, home, texts)],
        { State: ConnectionState.Off, Now.TorOnly: not TorOnlyState.Off } => [NewIdentity(home, texts), TorOnly(texts)],
        { IsProxyMissing: true } => [NewIdentity(home, texts), Of(NextStep.SetProxyByHand, home, texts)],
        _ => [NewIdentity(home, texts), new HomeButton(HomeAction.LookUpAddress, texts["button.refresh"], CanPress: HomeAddress.CanAsk(home), Tip: !home.IsOn ? texts["address.askTip"] : home.HidesRelays ? texts["address.artiHop"] : null)],
    };

    public static HomeButton Of(NextStep step, HomeCase home, Texts texts)
    {
        var (action, key) = step switch
        {
            NextStep.TryAgain => (HomeAction.Connect, "button.again"),
            NextStep.CheckConnection => (HomeAction.OpenNetworkSettings, "button.network"),
            NextStep.SetClock => (HomeAction.OpenClockSettings, "button.clock"),
            NextStep.AskTorForBridges => (HomeAction.GetBridges, "button.ask"),
            NextStep.AddBridges => (HomeAction.OpenBridges, "button.add"),
            NextStep.OpenBridges => (HomeAction.OpenBridges, "button.bridges"),
            NextStep.OtherWay => (HomeAction.OtherWay, "button.other"),
            NextStep.OtherExit when home.Settings.Get(SettingsRegistry.ExitRelay) is null => (HomeAction.ChooseExit, "button.country"),
            NextStep.OtherExit => (HomeAction.OpenRelays, "button.relay"),
            NextStep.AnyExit => (HomeAction.AnyExit, "button.anyCountry"),
            NextStep.OtherFirstRelay => (HomeAction.OpenRelays, home.Settings.Get(SettingsRegistry.EntryRelay) is null ? "button.country" : "button.relay"),
            NextStep.AnyFirstRelay => (HomeAction.AnyFirstRelay, "button.anyRelay"),
            NextStep.CheckVirusScanner => (HomeAction.HelpWithScanner, "button.scanner"),
            NextStep.AllowInFirewall => (HomeAction.HelpWithFirewall, "button.firewall"),
            NextStep.CheckUpstreamProxy => (HomeAction.CheckProxy, "button.proxy"),
            NextStep.SendProxyProgramDirect => (HomeAction.OpenApps, "button.direct"),
            NextStep.ChangeSharing => (HomeAction.ChangeSharing, "button.share"),
            NextStep.ChangePort => (HomeAction.ChangePort, "button.port"),
            NextStep.AskForRightsAgain => (HomeAction.Connect, "button.admin"),
            NextStep.OnlyMyBrowser => (HomeAction.OnlyMyBrowser, "button.browser"),
            NextStep.ShowCommandForRights => (HomeAction.CopyCommand, "button.command"),
            NextStep.CloseOldVersion => (HomeAction.CloseOldVersion, "button.closeOld"),
            NextStep.SetProxyByHand => (HomeAction.HelpWithBrowser, "button.manual"),
            NextStep.ReleaseTraffic => (HomeAction.ReleaseTraffic, "button.release"),
            NextStep.Repair => (HomeAction.Repair, "button.repair"),
            NextStep.CopyReport => (HomeAction.CopyReport, "button.report"),
            _ => throw new ArgumentOutOfRangeException(nameof(step), step, "A step without a button."),
        };
        return new HomeButton(action, texts[key]);
    }

    private static ImmutableArray<HomeButton> AfterFailure(HomeCase home, FailureReport failure, Texts texts)
    {
        // Nothing can close an OnionHop 3 yet, and a button that does nothing is worse than none. The sentence says what to do.
        ImmutableArray<HomeButton> steps = [.. failure.NextSteps.Where(step => step != NextStep.CloseOldVersion).Take(Most).Select(step => Of(step, home, texts))];
        if (home.HasLeftovers) steps = [Repair(texts), .. steps.Where(button => button.Action != HomeAction.Repair).Take(1)];
        if (home.HasBlock && steps.All(button => button.Action != HomeAction.ReleaseTraffic))
        {
            // Nobody can sign in to a Wi-Fi while everything is blocked, so there it stands first.
            steps = failure.Main.Code == ReasonCode.NothingGetsOut ? [Release(texts), Of(NextStep.TryAgain, home, texts)] : [.. steps.Take(1), Release(texts)];
        }

        // Without a connection it keeps everything else offline, like a block.
        if (home is { IsTorOnly: true, HasBlock: false }) steps = [.. steps.Take(1), TorOnly(texts)];

        return [.. steps.Select((button, place) => button with { IsNext = place == 0 })];
    }

    private static HomeButton NewIdentity(HomeCase home, Texts texts) =>
        new(HomeAction.NewIdentity, texts["button.newIdentity"], CanPress: home.IsOn && home.Facts.News != RouteNews.Taken);

    private static HomeButton Release(Texts texts) => new(HomeAction.ReleaseTraffic, texts["button.release"]);

    /// <summary>Leads to its switch.</summary>
    private static HomeButton TorOnly(Texts texts) => new(HomeAction.OpenTorOnly, texts["settings.torOnly"]);

    private static HomeButton Repair(Texts texts) => new(HomeAction.Repair, texts["button.repair"]);
}
