using System.Collections.Immutable;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;

namespace OnionHop.App.Start;

/// <summary>What a connection was asked for.</summary>
internal sealed record Wish(AppSettings Settings, OwnBridges Own);

/// <summary>What the connection that stands does, and what it did not want to do.</summary>
/// <param name="Taken">What it does.</param>
/// <param name="Refused">Stays in the settings and is left out of what the connection is asked for.</param>
internal sealed record StandingWishes(Wish Taken, ImmutableArray<RefusedWish> Refused)
{
    /// <summary>Why it goes on without something that the user has chosen. Null: it does everything.</summary>
    public Reason? Why => Refused.LastOrDefault()?.Why;

    /// <summary>What to ask for after a change.</summary>
    /// <param name="wanted">What the user has chosen now.</param>
    /// <param name="now">Tells the bridge that is in use.</param>
    public Wish Next(Wish wanted, Snapshot now) => new(
        StillRefused(wanted.Settings).Aggregate(wanted.Settings, (settings, refused) => refused.LeaveOut(settings, Taken.Settings)),
        NeedsNewList(wanted, now) ? wanted.Own : Taken.Own);

    /// <param name="wanted">What the user had chosen when it was asked.</param>
    /// <param name="asked">What it was asked for.</param>
    /// <param name="refusal">Null: it does that now.</param>
    public StandingWishes Answered(Wish wanted, Wish asked, Reason? refusal)
    {
        var refused = StillRefused(wanted.Settings);
        return refusal is null ? new StandingWishes(asked, refused) : this with { Refused = refused.Add(new RefusedWish(asked.Settings, refusal)) };
    }

    /// <summary>
    /// Whether Tor goes through a bridge that the user has taken away. It can also change to one of those by itself, because
    /// they stay in its list until the next connect.
    /// </summary>
    public bool IsThroughGone(OwnBridges own, RouteInfo route) => !own.Usable.Any(route.IsThrough) && Gone(own).Any(line => route.IsThrough(line) || MayBeThrough(route, line));

    /// <summary>
    /// Another list means another start of Tor. A bridge that is new or was not in use is no reason to end a connection that
    /// works (#70).
    /// </summary>
    private bool NeedsNewList(Wish wanted, Snapshot now)
    {
        if (now.State is not ConnectionState.Connected || wanted.Settings.Get(SettingsRegistry.Bridges) != Taken.Settings.Get(SettingsRegistry.Bridges)) return true;

        // Nobody may stay on a bridge that they have taken away only because OnionHop does not know which one is in use.
        return IsThroughGone(wanted.Own, now.Route) || (!now.Route.KnowsBridge && !Gone(wanted.Own).IsEmpty);
    }

    /// <summary>A line for meek may have no fingerprint. If Tor is at none of the others, it can be this one.</summary>
    private static bool MayBeThrough(RouteInfo route, BridgeLine line) => line.Fingerprint is null && route.KnowsBridge;

    private ImmutableArray<BridgeLine> Gone(OwnBridges own) => [.. Taken.Own.Usable.Except(own.Usable)];

    private ImmutableArray<RefusedWish> StillRefused(AppSettings wanted) => Refused.RemoveAll(refused => !refused.IsStillIn(wanted));
}

/// <summary>
/// A wish that the connection has refused. It comes back only when the user changes something that belongs to it. Otherwise
/// another language would bring back the question for admin rights.
/// </summary>
/// <param name="Asked">The settings with it.</param>
/// <param name="Why">What it has said.</param>
internal sealed record RefusedWish(AppSettings Asked, Reason Why)
{
    /// <summary>What has to change before the answer can be another one.</summary>
    private ImmutableArray<Setting> Parts => Why.Code switch
    {
        ReasonCode.CountryHasNoExit or ReasonCode.PinnedExitUnavailable => [SettingsRegistry.ExitRelay, SettingsRegistry.ExitCountry],
        ReasonCode.UpstreamProxyInsideTunnel => [SettingsRegistry.Coverage, SettingsRegistry.Apps, SettingsRegistry.UpstreamType, SettingsRegistry.UpstreamAddress],
        ReasonCode.TunnelStartFailed => [SettingsRegistry.Coverage, SettingsRegistry.Apps, SettingsRegistry.Sites],
        _ => [SettingsRegistry.Coverage, SettingsRegistry.Block],
    };

    public bool IsStillIn(AppSettings wanted) => Parts.All(part => wanted.TextOf(part) == Asked.TextOf(part));

    /// <summary>The same settings, but in this as the connection has it.</summary>
    public AppSettings LeaveOut(AppSettings wanted, AppSettings taken) => Parts.Aggregate(wanted, (settings, part) => settings.WithText(part, taken.TextOf(part)) ?? settings);
}
