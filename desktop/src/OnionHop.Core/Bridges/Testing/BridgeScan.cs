using OnionHop.Core.Bridges.Supply;
using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;

namespace OnionHop.Core.Bridges.Testing;

/// <summary>
/// The click on "Start scan". It can come before the first connect and without a network, so it puts the bridge program into
/// its place itself, and finds out whether a silence comes from the bridges or from this computer.
/// </summary>
public sealed class BridgeScan : IAsyncDisposable
{
    private readonly Func<UpstreamProxy?, BridgeTester> _testerFor;
    private readonly Func<UpstreamProxy?, CancellationToken, Task<bool>> _anybodyAnswers;
    private readonly Clicks _clicks = new();

    public BridgeScan(ComputerParts computer)
        : this(
            proxy => new BridgeTester(TestDoor.ToInternet(proxy), door => new ServerCheck(door), cancel => BridgeSupply.StartProgramAsync(computer, proxy, cancel), computer.Time, computer.Log),
            new InternetTest(InternetTest.Addresses, computer.Time).AnybodyAnswersAsync)
    {
    }

    internal BridgeScan(Func<UpstreamProxy?, BridgeTester> testerFor, Func<UpstreamProxy?, CancellationToken, Task<bool>> anybodyAnswers) =>
        (_testerFor, _anybodyAnswers) = (testerFor, anybodyAnswers);

    /// <param name="bridges">In the order in which they are asked.</param>
    /// <param name="limits">How much it may do.</param>
    /// <param name="proxy">The proxy of the user.</param>
    /// <param name="tell">Gets every bridge as soon as it is clear what it does. Called by one thread at a time.</param>
    /// <param name="cancel">When the user does not want it any more. What was told until then counts.</param>
    /// <exception cref="OperationCanceledException">The caller cancels, or the program ends.</exception>
    public Task<BridgeTestReport> RunAsync(IEnumerable<BridgeLine> bridges, TestLimits limits, UpstreamProxy? proxy, Action<TestedBridge>? tell, CancellationToken cancel) =>
        _clicks.RunAsync(
            async over =>
            {
                var report = await _testerFor(proxy).TestAsync(bridges, limits, tell, over).ConfigureAwait(false);
                var isAllSilent = report is { Asked: > 0, Problem: null } && !report.Answered.Any();
                return isAllSilent && !await _anybodyAnswers(proxy, over).ConfigureAwait(false)
                    ? report with { Problem = new Reason(ReasonCode.NoNetwork, "Nobody in the internet answers") }
                    : report;
            },
            cancel);

    /// <summary>Ends a scan that is running and waits for its program.</summary>
    public ValueTask DisposeAsync() => _clicks.DisposeAsync();
}
