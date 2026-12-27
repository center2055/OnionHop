using OnionHop.App.Controls;
using OnionHop.Core.Connecting;
using OnionHop.Tunnel;

namespace OnionHop.App.Shell;

internal enum StateTone
{
    Rest,
    Working,

    /// <summary>Only for a connection that is certain (#83).</summary>
    Protected,

    /// <summary>Not protected, or not certain.</summary>
    Trouble,
}

/// <summary>The state in one word, for the foot of the menu and the tray.</summary>
/// <param name="Key">Of the text.</param>
/// <param name="Tone">The word has this colour, so there is no second sign to learn.</param>
internal sealed record StateWord(string Key, StateTone Tone)
{
    public static StateWord Of(Snapshot now) => now.State switch
    {
        ConnectionState.NeedsPermission or ConnectionState.Preparing or ConnectionState.Connecting => new("state.connecting", StateTone.Working),
        ConnectionState.Checking => new("state.checking", StateTone.Working),
        ConnectionState.Connected when IsCertain(now) => new("state.connected", LeadsSomething(now) ? StateTone.Protected : StateTone.Working),
        // The tunnel is being started again.
        ConnectionState.Connected when now.Tunnel == TunnelCarrying.No => new("state.reconnecting", StateTone.Trouble),
        ConnectionState.Connected => new("state.notCertain", StateTone.Trouble),
        ConnectionState.Reconnecting => new("state.reconnecting", StateTone.Trouble),
        ConnectionState.NoInternet => new("state.noInternet", StateTone.Trouble),
        ConnectionState.Failed failed => new(HadBeenConnected(now, failed.Report) ? "state.ended" : "state.failed", StateTone.Trouble),
        ConnectionState.Disconnecting => new("state.disconnecting", StateTone.Rest),
        _ => new("state.off", StateTone.Rest),
    };

    /// <summary>Whoever only wants the browser in Tor needs no tunnel, so there is nothing that could fail to carry.</summary>
    public static bool IsCertain(Snapshot now) =>
        now.Tunnel == TunnelCarrying.Yes || (now.Tunnel == TunnelCarrying.NotApplicable && now.Coverage is not (Coverage.SomeApps or Coverage.WholeComputer));

    /// <summary>Whether anything is protected at all. Whoever wants only some apps in Tor may have chosen none yet.</summary>
    public static bool LeadsSomething(Snapshot now) => now.Coverage is not Coverage.SomeApps { Apps: var apps } || apps.Any(rule => rule.Path == TrafficPath.Tor);

    public static bool HadBeenConnected(Snapshot now, FailureReport report) =>
        report.Main.Code is ReasonCode.TunnelStopped or ReasonCode.BlockNotReleased || now.Attempts.Any(attempt => attempt.Result == AttemptResult.Works);
}

/// <summary>The large round button.</summary>
/// <param name="Key">Of the word on it, which says what the next press does.</param>
/// <param name="Look">Its colours and its ring.</param>
/// <param name="Percent">How far the ring is filled while it works.</param>
/// <param name="Connects">A press connects. Otherwise it ends what is there.</param>
/// <param name="CanPress">Off while everything is being undone, because then a press can change nothing.</param>
internal sealed record StartView(string Key, StartLook Look, double Percent = 0, bool Connects = false, bool CanPress = true)
{
    private const string Cancel = "start.cancel", Disconnect = "start.disconnect";

    public static StartView Of(Snapshot now) => now.State switch
    {
        ConnectionState.NeedsPermission or ConnectionState.Preparing => new(Cancel, StartLook.Working),
        ConnectionState.Connecting connecting => new(Cancel, StartLook.Working, connecting.Now.Percent),
        ConnectionState.Checking => new(Cancel, StartLook.Working, 100),
        ConnectionState.Connected when StateWord.IsCertain(now) && StateWord.LeadsSomething(now) => new(Disconnect, StartLook.Protected),
        ConnectionState.Connected => new(Disconnect, StartLook.Working, 100),
        ConnectionState.Reconnecting => new(Disconnect, StartLook.Trouble),
        ConnectionState.NoInternet => new(Disconnect, StartLook.Working),
        ConnectionState.Disconnecting => new(Disconnect, StartLook.Working, CanPress: false),
        _ => new("start.connect", StartLook.Ready, Connects: true),
    };
}
