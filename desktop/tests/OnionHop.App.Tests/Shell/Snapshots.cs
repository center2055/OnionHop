using OnionHop.Core.Connecting;

namespace OnionHop.App.Tests.Shell;

/// <summary>One of every state that the window can show.</summary>
internal static class Snapshots
{
    private static readonly DateTimeOffset Noon = new(2026, 10, 3, 12, 0, 0, TimeSpan.Zero);

    public static Attempt Try(int percent = 0, AttemptResult result = AttemptResult.Running) =>
        new(1, Way.Direct, AttemptOrigin.Chosen, Noon, TimeSpan.FromSeconds(4), percent, default, 0, null, result, null);

    public static Snapshot Off => Snapshot.Off;

    public static Snapshot NeedsPermission => In(new ConnectionState.NeedsPermission());

    public static Snapshot Preparing => In(new ConnectionState.Preparing(PrepareStep.Files));

    public static Snapshot Connecting => In(new ConnectionState.Connecting(Try(48), 3));

    public static Snapshot Checking => In(new ConnectionState.Checking(Try(100)));

    public static Snapshot Connected => In(new ConnectionState.Connected(Noon, Way.Direct, null)) with { Attempts = [Try(100, AttemptResult.Works)] };

    public static Snapshot NotCertain => Connected with { Tunnel = TunnelCarrying.NotSure };

    public static Snapshot Reconnecting => In(new ConnectionState.Reconnecting(new Reason(ReasonCode.EngineStopped), null, null));

    public static Snapshot NoInternet => In(new ConnectionState.NoInternet(Noon));

    public static Snapshot Failed => In(new ConnectionState.Failed(FailureReport.Of(new Reason(ReasonCode.NothingAnswered))));

    public static Snapshot Ended => Failed with { Attempts = [Try(100, AttemptResult.Works)] };

    public static Snapshot Disconnecting => In(new ConnectionState.Disconnecting());

    private static Snapshot In(ConnectionState state) => Snapshot.Off with { State = state };
}
