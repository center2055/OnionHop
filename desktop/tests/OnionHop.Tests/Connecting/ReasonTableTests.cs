using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;

namespace OnionHop.Tests.Connecting;

public sealed class ReasonTableTests
{
    public static TheoryData<ReasonCode> Codes => [.. Enum.GetValues<ReasonCode>()];

    public static TheoryData<ReasonCode> Failures => [.. Enum.GetValues<ReasonCode>().Except([ReasonCode.Canceled])];

    [Theory]
    [MemberData(nameof(Codes))]
    public void Every_code_has_a_row(ReasonCode code) => Assert.NotNull(ReasonTable.Of(code));

    [Theory]
    [MemberData(nameof(Failures))]
    public void Every_failure_breaks_somewhere_and_offers_one_to_three_steps(ReasonCode code)
    {
        var report = FailureReport.Of(new Reason(code));

        Assert.InRange(report.NextSteps.Length, 1, 3);
        Assert.Distinct(report.NextSteps);
    }

    [Fact]
    public void A_cancel_is_no_failure()
    {
        Assert.Equal((null, true), (ReasonTable.Of(ReasonCode.Canceled).BreaksAt, ReasonTable.Of(ReasonCode.Canceled).NextSteps.IsEmpty));
        Assert.Throws<ArgumentException>(() => FailureReport.Of(new Reason(ReasonCode.Canceled)));
    }

    [Fact]
    public void Only_reasons_of_the_way_itself_are_remembered_for_this_network() => // (#89)
        Assert.Equal(
            [ReasonCode.NothingAnswered, ReasonCode.NoConnectionToBridge, ReasonCode.HandshakeNotFinished, ReasonCode.DownloadStalled, ReasonCode.NoTraffic],
            Enum.GetValues<ReasonCode>().Where(code => ReasonTable.Of(code).Remember));

    [Fact]
    public void The_next_way_is_only_tried_where_it_can_help() =>
        Assert.Equal(
            [
                ReasonCode.NothingAnswered, ReasonCode.NoConnectionToBridge, ReasonCode.HandshakeNotFinished, ReasonCode.DownloadStalled, ReasonCode.NoTraffic,
                ReasonCode.TransportDidNotStart, ReasonCode.TransportBlockedLocally, ReasonCode.NoBridges, ReasonCode.EngineStopped,
            ],
            Enum.GetValues<ReasonCode>().Where(code => !ReasonTable.Of(code).EndsTries));

    [Theory]
    [MemberData(nameof(Failures))]
    public void The_steps_fit_the_place_where_it_breaks(ReasonCode code)
    {
        var row = ReasonTable.Of(code);
        var bridgeSteps = row.NextSteps.Any(step => step is NextStep.AskTorForBridges or NextStep.AddBridges or NextStep.OpenBridges or NextStep.OtherFirstRelay);

        Assert.True(!bridgeSteps || row.BreaksAt == RouteStop.FirstHop);
        Assert.Equal(row.BreaksAt == RouteStop.Exit, row.NextSteps.Contains(NextStep.OtherExit));
        Assert.Equal(code == ReasonCode.ClockWrong, row.NextSteps.Contains(NextStep.SetClock));
    }

    /// <summary>Whoever has chosen too much, or has no rights, gets out of it with one press.</summary>
    [Theory]
    [InlineData(ReasonCode.CountryHasNoExit, NextStep.OtherExit, NextStep.AnyExit)]
    [InlineData(ReasonCode.PinnedExitUnavailable, NextStep.OtherExit, NextStep.AnyExit)]
    [InlineData(ReasonCode.PinnedFirstRelayUnavailable, NextStep.OtherFirstRelay, NextStep.AnyFirstRelay)]
    [InlineData(ReasonCode.NoRightsHere, NextStep.ShowCommandForRights, NextStep.OnlyMyBrowser)]
    [InlineData(ReasonCode.ConfigRefused, NextStep.CopyReport, NextStep.TryAgain)]
    public void A_choice_that_cannot_work_can_be_given_up_at_once(ReasonCode code, NextStep first, NextStep second) =>
        Assert.Equal([first, second], ReasonTable.Of(code).NextSteps);

    [Fact]
    public void Every_step_is_offered_somewhere() =>
        Assert.Empty(Enum.GetValues<NextStep>().Except(Enum.GetValues<ReasonCode>().SelectMany(code => ReasonTable.Of(code).NextSteps)));

    [Theory]
    [InlineData(0, BootstrapStage.NotStarted, ReasonCode.NothingAnswered)]
    [InlineData(1, BootstrapStage.TransportStarting, ReasonCode.TransportDidNotStart)]
    [InlineData(2, BootstrapStage.Connecting, ReasonCode.NoConnectionToBridge)] // Only dead bridges.
    [InlineData(3, BootstrapStage.ConnectingToProxy, ReasonCode.UpstreamProxyFailed)]
    [InlineData(4, BootstrapStage.Connecting, ReasonCode.NoConnectionToBridge)]
    [InlineData(5, BootstrapStage.Connecting, ReasonCode.NoConnectionToBridge)]
    [InlineData(10, BootstrapStage.Connected, ReasonCode.HandshakeNotFinished)]
    [InlineData(14, BootstrapStage.Connected, ReasonCode.HandshakeNotFinished)]
    [InlineData(15, BootstrapStage.HandshakeDone, ReasonCode.DownloadStalled)]
    [InlineData(25, BootstrapStage.Directory, ReasonCode.DownloadStalled)]
    [InlineData(45, BootstrapStage.Relays, ReasonCode.DownloadStalled)]
    [InlineData(99, BootstrapStage.Circuits, ReasonCode.DownloadStalled)]
    [InlineData(100, BootstrapStage.Done, ReasonCode.NoTraffic)]
    public void The_percent_of_tor_name_the_step_and_its_reason(int percent, BootstrapStage stage, ReasonCode reason) // (#89)
    {
        Assert.Equal(stage, BootstrapStages.Of(percent));
        Assert.Equal(reason, stage.WhenStuck());
    }

    [Theory]
    [InlineData(10, Transport.Snowflake, BootstrapStage.Connecting)]
    [InlineData(10, Transport.Meek, BootstrapStage.Connecting)]
    [InlineData(10, Transport.Obfs4, BootstrapStage.Connected)]
    [InlineData(10, Transport.WebTunnel, BootstrapStage.Connected)]
    [InlineData(10, Transport.Direct, BootstrapStage.Connected)]
    [InlineData(14, Transport.Snowflake, BootstrapStage.Connected)]
    [InlineData(1, Transport.Snowflake, BootstrapStage.TransportStarting)]
    [InlineData(100, Transport.Meek, BootstrapStage.Done)]
    public void Snowflake_and_meek_have_an_answer_only_with_the_handshake(int percent, Transport kind, BootstrapStage stage) =>
        Assert.Equal(stage, BootstrapStages.Of(percent, kind));
}
