using System.Collections.Immutable;
using OnionHop.App.Home;
using OnionHop.Core.Connecting;
using OnionHop.Tunnel;

namespace OnionHop.App.Apps;

/// <summary>What the page shows beside the lines of the list.</summary>
/// <param name="Mode">What the choice above the list means.</param>
/// <param name="HasRules">Single programs and websites can have a way of their own in this mode.</param>
/// <param name="Notices">What somebody should know at once.</param>
/// <param name="Others">The lines for everything that has no rule.</param>
/// <param name="IsLive">What is set to Tor goes through Tor right now.</param>
/// <param name="Foot">Below the list.</param>
/// <param name="Sides">What the mode means for both sides: for what uses Tor and for the rest.</param>
/// <param name="Force">Whether the rules count now, or from when.</param>
/// <param name="Limits">What this mode cannot do. Empty: nothing that matters here.</param>
/// <param name="Country">Whether websites of the own country go past Tor.</param>
/// <param name="Sites">How many rules for websites there are.</param>
internal sealed record AppsUi(
    HomePick Mode,
    bool HasRules,
    ImmutableArray<AppsNotice> Notices,
    ImmutableArray<RuleUi> Others,
    bool IsLive,
    AppsFoot Foot,
    string Sides,
    string Force,
    string Limits,
    CountryUi Country,
    string Sites);

/// <summary>A warm line, and what helps.</summary>
internal sealed record AppsNotice(string Text, AppsButton? Button = null);

/// <param name="Name">Of the chosen program. Empty: none is.</param>
/// <param name="Text">What it is about.</param>
/// <param name="Buttons">What can be done now.</param>
internal sealed record AppsFoot(string Name, string Text, ImmutableArray<AppsButton> Buttons);

/// <param name="Action">What it does.</param>
/// <param name="Text">What stands on it.</param>
/// <param name="Tip">Says more. Null: the text is enough.</param>
/// <param name="Rule">What it sets, if it is not for the chosen program.</param>
internal sealed record AppsButton(AppsAction Action, string Text, string? Tip = null, AppRule? Rule = null);

internal enum AppsAction
{
    Add,
    NewRoute,

    /// <summary>The rule finds the program by its place from now on, and no longer by its name.</summary>
    UseItsPlace,

    Remove,
    Undo,
    SetRule,
}

/// <summary>One line of a list with rules.</summary>
/// <param name="Name">Of the program or the website, for people.</param>
/// <param name="Detail">How it is found.</param>
/// <param name="Way">Which button is marked.</param>
/// <param name="TorName">The first button for a screen reader.</param>
/// <param name="DirectName">The second one.</param>
/// <param name="BlockedName">The last one.</param>
internal sealed record RuleUi(string Name, string Detail, TrafficPath Way, string TorName, string DirectName, string BlockedName)
{
    /// <summary>The whole line for a screen reader.</summary>
    public string Spoken => Way switch
    {
        TrafficPath.Tor => TorName,
        TrafficPath.Direct => DirectName,
        _ => BlockedName,
    };

    /// <summary>The whole path. Null: the detail says everything.</summary>
    public string? Place { get; init; }

    /// <summary>Why it does nothing.</summary>
    public string? Problem { get; init; }

    public bool IsWebsite { get; init; }

    public bool IsTor => Way == TrafficPath.Tor;

    public bool IsDirect => Way == TrafficPath.Direct;

    public bool IsBlocked => Way == TrafficPath.Blocked;
}

/// <param name="Hint">Which country it is, and what these websites see.</param>
/// <param name="Problem">Why it does nothing although it is on.</param>
internal sealed record CountryUi(string Hint, string? Problem);
