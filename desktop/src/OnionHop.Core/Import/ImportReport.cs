using System.Collections.Immutable;

namespace OnionHop.Core.Import;

/// <summary>What was taken over from 3.x, for a page to show. The log gets only the numbers.</summary>
public sealed record ImportReport(ImmutableArray<ImportRow> Rows)
{
    public int NewBridges { get; init; }

    /// <summary>Lines that are no bridge or a kind that V4 does not have. They are in the list too, with the reason.</summary>
    public int UnusableBridges { get; init; }

    public int NewOnionAddresses { get; init; }

    /// <summary>Files of 3.x that are damaged. All others were taken.</summary>
    public ImmutableArray<string> DamagedFiles { get; init; } = [];

    public override string ToString() =>
        $"3.x: {Rows.Count(row => row.Outcome is ImportOutcome.Taken or ImportOutcome.Changed)} settings, {NewBridges} new bridges, "
        + $"{NewOnionAddresses} onion addresses, {Rows.Count(row => row.Outcome == ImportOutcome.Unreadable)} values and {DamagedFiles.Length} files not readable.";
}

/// <param name="Outcome">What became of it.</param>
/// <param name="Name">The key of our setting, or the name that 3.x has for something we do not have.</param>
/// <param name="Reason">Why it is not as it was.</param>
/// <param name="Value">As text. Empty for a secret.</param>
public sealed record ImportRow(ImportOutcome Outcome, string Name, ImportReason? Reason = null, string Value = "")
{
    // It can name programs, sites and relays of the user.
    public override string ToString() => $"{Outcome} {Name} {Reason}";
}

public enum ImportOutcome
{
    /// <summary>As it was in 3.x.</summary>
    Taken,

    /// <summary>Something else than what stands in the file of 3.x, with the reason.</summary>
    Changed,

    /// <summary>The user has already set it here, so the old value was left alone.</summary>
    Kept,

    /// <summary>Not in V4, or left out for the reason that is given.</summary>
    Gone,

    /// <summary>Damaged, or no value that this setting can have.</summary>
    Unreadable,
}

/// <summary>The app has one sentence for each.</summary>
public enum ImportReason
{
    // Corrections

    /// <summary>3.x saved "off" for nearly everyone without anybody having chosen it (3.13).</summary>
    SystemProxyWasNoChoice,

    /// <summary>obfs4 was the old default, and Smart Connect ignored it.</summary>
    BridgeKindWasNoChoice,

    UpdateNoticeWasNoChoice,

    /// <summary>On Linux "Mixed" was the old default, and firewalls block it (#97).</summary>
    TunnelStackWasNoChoice,

    /// <summary>Own bridges were always used up to 3.8, whatever the source said (#70).</summary>
    OwnBridgesWereInUse,

    BridgeKindIsGone,

    /// <summary>In 3.x browsers went through Tor without being named. Now each has a line.</summary>
    BrowsersHaveLines,

    ClassicTorInsteadOfArti,

    // Left out

    /// <summary>They only counted for single apps. With the whole computer they would now go around Tor.</summary>
    DirectOnlyCountedForApps,

    /// <summary>More rules than the tunnel takes.</summary>
    TooManyRules,

    OneBridgeSource,
    MiddleRelay,
    PlannerDoesIt,
    AmpCacheIsFixed,
    GraphicsChooseThemselves,
    NamesGoToTor,
    OnlyOneTunnelProgram,
    WholeComputerDoesIt,
    HomeShowsIt,
    LinkOnHome,
    TellsOthersAboutTor,
    UdpNeverLeaves,

    /// <summary>Without it Windows asks the network for names as well.</summary>
    StrictRouteStaysOn,
    ColoursHaveAMeaning,
    RefreshesItself,
    HelperStartsWhenNeeded,
}
