using System.Collections.Immutable;
using OnionHop.App.Controls;
using OnionHop.App.Shell;
using OnionHop.Core.Connecting;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;

namespace OnionHop.App.Home;

/// <summary>Everything that the page Home shows. The page only draws it.</summary>
/// <param name="Headline">What is true now.</param>
/// <param name="Sentence">What follows from it.</param>
/// <param name="IsWarm">The headline says that something is not as it should be.</param>
/// <param name="Start">The round button.</param>
/// <param name="Route">The relays.</param>
/// <param name="Buttons">What helps now, the best one first.</param>
/// <param name="Note">What does not go through Tor.</param>
/// <param name="Strip">The row at the foot of the card.</param>
/// <param name="Mode">What uses Tor.</param>
/// <param name="Exit">The country that websites see.</param>
/// <param name="Way">How Tor is reached.</param>
/// <param name="Protection">The switch below the three choices.</param>
/// <param name="Address">What the card with the address says.</param>
/// <param name="Shared">Where other devices reach Tor, while it is shared (#85).</param>
internal sealed record HomeUi(
    string Headline,
    string Sentence,
    bool IsWarm,
    StartView Start,
    RelayRoute Route,
    ImmutableArray<HomeButton> Buttons,
    string Note,
    HomeStrip Strip,
    HomePick Mode,
    HomePick Exit,
    HomePick Way,
    HomeSwitch Protection,
    AddressView Address,
    ImmutableArray<CopyLine> Shared);

/// <summary>What the page knows besides the connection and the settings.</summary>
internal sealed record HomeFacts
{
    public DateTimeOffset Now { get; init; }

    public required SystemKind System { get; init; }

    /// <summary>Some desktops have no setting for a proxy, so the user has to type the address into the browser.</summary>
    public bool HasSystemProxy { get; init; } = true;

    /// <summary>Bytes in a second.</summary>
    public long Down { get; init; }

    public long Up { get; init; }

    /// <summary>When a connection that stood has lost Tor.</summary>
    public DateTimeOffset? LostSince { get; init; }

    public RouteNews News { get; init; }

    /// <summary>The tunnel was away and runs again, but nobody has seen yet that it carries.</summary>
    public bool IsTunnelBack { get; init; }

    public AddressFacts Address { get; init; } = new();

    /// <summary>The files with the settings cannot be read, so only the user can say whether to connect without them.</summary>
    public bool AsksFirst { get; init; }

    /// <summary>Choices that this connection cannot follow.</summary>
    public ImmutableArray<UnusedSetting> Unused { get; init; } = [];

    /// <summary>Why the connection goes on without a setting that was changed meanwhile. Null: it has taken them all.</summary>
    public ReasonCode? NotTaken { get; init; }

    /// <summary>The button that has just copied something.</summary>
    public HomeAction? Copied { get; init; }
}

/// <summary>What became of the last wish for a new route, as long as the page says it.</summary>
internal enum RouteNews
{
    None,
    Taken,
    TooSoon,

    /// <summary>Tor stands and refuses.</summary>
    Refused,
}

/// <summary>What the page knows about the card with the address. That of the exit is not in here, because the connection tells it.</summary>
/// <param name="IsOpen">The user wants to see the address.</param>
/// <param name="IsLooking">A server is being asked for the own one.</param>
/// <param name="HasFailed">None has answered.</param>
/// <param name="Found">The own one.</param>
internal sealed record AddressFacts(bool IsOpen = false, bool IsLooking = false, bool HasFailed = false, string? Found = null);

/// <param name="Text">Words instead of the address. Null: there is one, shown or hidden.</param>
/// <param name="Shown">The address, if it is open.</param>
/// <param name="Hint">Whose address it is, or what a click does.</param>
/// <param name="Does">The word for a click: show or hide.</param>
/// <param name="CanAsk">A click shows it, and looks it up before that if nobody knows it.</param>
/// <param name="Tip">Says it if a click asks a server without Tor.</param>
internal sealed record AddressView(string? Text, string? Shown, string Hint, string Does, bool CanAsk = false, string? Tip = null)
{
    /// <summary>There is one, or a click finds it, but nobody has asked to see it.</summary>
    public bool IsHidden => Text is null && Shown is null;

    /// <summary>For a screen reader, which cannot read the dots.</summary>
    public string Name => Text ?? Shown ?? Hint;
}

/// <summary>Something to type in elsewhere, so it can be copied.</summary>
/// <param name="Label">What it is.</param>
/// <param name="Value">Always from left to right.</param>
internal sealed record CopyLine(string Label, string Value);

/// <summary>What a button on Home does.</summary>
internal enum HomeAction
{
    Connect,
    ConnectAnyway,
    NewIdentity,
    LookUpAddress,
    ReleaseTraffic,
    Repair,
    OtherWay,
    AnyExit,
    AnyFirstRelay,
    OnlyMyBrowser,
    CloseOldVersion,
    ChooseExit,
    OpenBridges,
    OpenRelays,
    OpenApps,
    ChangePort,
    ChangeSharing,
    CheckProxy,
    OpenTorOnly,
    OpenNetworkSettings,
    OpenClockSettings,
    HelpWithScanner,
    HelpWithFirewall,
    HelpWithBrowser,
    CopyReport,
    CopyCommand,
    GetBridges,
    AskTor,
    LoadLists,
    ConnectWithNewBridges,
    TakeOverAgain,
    SaveSettings,
    UseFile,
    DeleteStored,
    CloseSheet,
}

/// <param name="Action">What it does.</param>
/// <param name="Text">Its word.</param>
/// <param name="IsNext">Marked, because it helps best.</param>
/// <param name="CanPress">Off while it would do nothing.</param>
/// <param name="Tip">What the word does not say.</param>
/// <param name="Done">It has just copied something, and says this for a moment.</param>
internal sealed record HomeButton(HomeAction Action, string Text, bool IsNext = false, bool CanPress = true, string? Tip = null, string? Done = null)
{
    public bool IsDone => Done is not null;

    /// <summary>For a screen reader. The page shows a sign.</summary>
    public string Name => Done ?? Text;
}

/// <summary>One of the three choices, as its field shows it.</summary>
/// <param name="Text">What is chosen.</param>
/// <param name="Hint">What it means, or what it is right now.</param>
/// <param name="IsLive">The hint tells what is right now.</param>
internal sealed record HomePick(string Text, string Hint, bool IsLive = false);

/// <param name="IsBlock">The switch is for the block, otherwise for the system proxy.</param>
/// <param name="Title">What it switches.</param>
/// <param name="Hint">What that means.</param>
/// <param name="IsOn">Whether it is on.</param>
/// <param name="CanChange">Off where the system cannot do it.</param>
internal sealed record HomeSwitch(bool IsBlock, string Title, string Hint, bool IsOn, bool CanChange = true);

/// <summary>The row at the foot of the card: how long and how much, or the tries.</summary>
/// <param name="HasTries">The cells are tries.</param>
/// <param name="IsIdle">There is no connection, so all values are nothing.</param>
/// <param name="Cells">Three amounts, or up to four tries.</param>
internal sealed record HomeStrip(bool HasTries, bool IsIdle, ImmutableArray<StripCell> Cells);

/// <param name="Title">The kind of amount, or the way of the try.</param>
/// <param name="Value">The amount, or what became of the try.</param>
/// <param name="Aside">The speed.</param>
/// <param name="IsRunning">This is the try that runs now.</param>
internal sealed record StripCell(string Title, string Value, string Aside = "", bool IsRunning = false);
