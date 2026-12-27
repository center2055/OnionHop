using System.Collections.Immutable;
using OnionHop.App.Languages;
using OnionHop.Core.Bridges;
using OnionHop.Core.Bridges.Supply;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;

namespace OnionHop.App.Home;

/// <summary>Where the wish for new bridges stands.</summary>
internal abstract record BridgeNews
{
    private BridgeNews() { }

    /// <summary>The user reads what each way shows to the provider.</summary>
    public sealed record Choice : BridgeNews;

    public sealed record Asking : BridgeNews;

    public sealed record Loading : BridgeNews;

    public sealed record FromTor(TorsAnswer Answer) : BridgeNews;

    public sealed record Lists(LoadResult Result) : BridgeNews;
}

/// <summary>
/// The sheet behind "Ask Tor for bridges". It first says what the provider can see, and only a button on it sends anything
/// (3.9, 3.11).
/// </summary>
internal static class BridgeSheet
{
    public static HomeSheet Of(BridgeNews news, HomeCase home, Texts texts)
    {
        var (ask, load) = (Button(HomeAction.AskTor, "button.ask"), Button(HomeAction.LoadLists, "button.load"));
        var tryThem = Button(HomeAction.ConnectWithNewBridges, "button.again");
        return news switch
        {
            BridgeNews.Choice => Sheet(texts["bridges.text"], [ask, load]) with { Steps = [new SheetStep("•", texts["bridges.ask"]), new SheetStep("•", texts["bridges.load"])] },
            BridgeNews.Asking => Sheet(texts["bridges.asking"], [Button(HomeAction.CloseSheet, "common.cancel")]),
            BridgeNews.Loading => Sheet(texts["bridges.loading"], [Button(HomeAction.CloseSheet, "common.cancel")]),
            BridgeNews.FromTor { Answer: TorsAnswer.Bridges { Lines.IsEmpty: true } } => Sheet(texts["bridges.none"], [load]),
            BridgeNews.FromTor { Answer: TorsAnswer.Bridges { IsClockWrong: true } got } => Sheet($"{texts.Count("bridges.got", got.Lines.Length)} {texts["bridges.clock"]}", [Button(HomeAction.OpenClockSettings, "button.clock"), tryThem]) with { After = WhatChanges() },
            BridgeNews.FromTor { Answer: TorsAnswer.Bridges got } => Sheet(texts.Count("bridges.got", got.Lines.Length), [tryThem]) with { After = WhatChanges() },
            BridgeNews.FromTor { Answer: TorsAnswer.NoAnswer { Why: { } why } } => Sheet(WhyNot(why), [.. ReasonTable.Of(why.Code).NextSteps.Take(1).Select(step => HomeButtons.Of(step, home, texts)), ask]),
            BridgeNews.FromTor => Sheet(texts["bridges.noAnswer"], [ask, load]),
            BridgeNews.Lists { Result: LoadResult.Loaded } => Sheet(texts["bridges.loaded"], [tryThem]) with { After = WhatChanges() },
            BridgeNews.Lists { Result: LoadResult.UpToDate } => Sheet(texts["bridges.upToDate"], [ask]),
            _ => Sheet(texts["bridges.noList"], [ask, load]),
        };

        HomeSheet Sheet(string text, ImmutableArray<HomeButton> buttons) => new(texts["bridges.title"], text, "", [], [], "", [buttons[0] with { IsNext = true }, .. buttons.Skip(1)]);

        HomeButton Button(HomeAction action, string key) => new(action, texts[key]);

        string WhatChanges()
        {
            var use = home.Settings.Get(SettingsRegistry.Bridges);
            return WillUse(news, use) ? "" : texts.Say("bridges.wayChanges", HomePicks.NameOf(BridgeKinds.WiderThan(use), texts));
        }

        string WhyNot(Reason why)
        {
            var (headline, sentence) = HomeText.ReasonIn(home, why.Code, texts);
            return $"{headline}. {sentence}";
        }
    }

    /// <summary>Whether a connection with this choice tries what has come. Somebody's own bridges or a single kind keep all others out.</summary>
    public static bool WillUse(BridgeNews news, BridgeUse use) => use switch
    {
        BridgeUse.Automatic or BridgeUse.Always => true,
        BridgeUse.Own or BridgeUse.Never => false,
        _ => news switch
        {
            BridgeNews.FromTor { Answer: TorsAnswer.Bridges got } => got.Lines.Any(line => line.Transport == BridgeKinds.KindOf(use)),
            BridgeNews.Lists => BridgeKinds.KindOf(use) is Transport.Obfs4 or Transport.WebTunnel or Transport.Plain,
            _ => false,
        },
    };
}
