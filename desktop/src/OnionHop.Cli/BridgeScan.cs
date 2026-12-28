using OnionHop.Core;
using OnionHop.Core.Bridges;
using OnionHop.Core.Bridges.Testing;
using OnionHop.Core.Settings;
using OnionHop.Core.Storage;

namespace OnionHop.Cli;

/// <summary>Tests which bridges answer in this network, and says and keeps what came of it.</summary>
/// <param name="terminal">The result goes to the output and everything else to the errors.</param>
/// <param name="data">Has the own bridges and the choice of bridges.</param>
/// <param name="time">When own bridges were tested.</param>
/// <param name="isJson">Whether the output is for a script.</param>
internal sealed class BridgeScan(Terminal terminal, UserData data, TimeProvider time, bool isJson)
{
    private const int Failure = Contracts.ExitCodes.Failure;

    /// <summary>Gives the exit code.</summary>
    public async Task<int> RunAsync(ScanOrder order, OpenConnection open, CancellationToken stop)
    {
        var bridges = order.Choose(open.Supply, data.Bridges.Current);
        if (bridges.IsEmpty) return Refuse($"There are no {order.Bridges} that could be tested.");

        // Said before anything goes out, so that somebody for whom that is dangerous can still end it.
        var proxy = RequestFrom.ProxyOf(data.Settings.Current);
        terminal.Warn(proxy is null
            ? "The test goes to the bridges without Tor. Your provider can see which servers this computer contacts, and may know some of them as bridges."
            : "The test goes to the bridges without Tor, through your proxy. Whoever runs it can see which servers this computer contacts, and may know some of them as bridges.");
        terminal.Warn($"Testing {bridges.Length} {order.Bridges}. Ctrl+C ends it.");

        var (done, works) = (0, 0);
        var report = await open.Tester(proxy).TestAsync(bridges, TestLimits.EveryOne, Count, stop);
        if (isJson) terminal.Say(JsonReport.Scan(order.JsonKind, report.Asked, report.Answered.Count()));
        foreach (var line in TextReport.Scan(report, order.Bridges)) Tell(line);
        if (report.Problem is { } problem) terminal.Warn(Sentences.Of(problem));

        if (order.IsOwn) data.Bridges.Update(own => own.WithTests(report.ToKeep(time.GetUtcNow())));
        var isDone = report.Problem is null;
        if (order.IsToUse) isDone &= UseOnly([.. report.Answered]);
        if (!await data.SavedAsync()) return Refuse("What was found could not be saved.");
        return isDone ? Contracts.ExitCodes.Success : Failure;

        void Count(TestedBridge tested)
        {
            if (tested.Answer == TestAnswer.Works) works++;
            if (++done % 10 == 0 || done == bridges.Length) terminal.Warn($"  {done} of {bridges.Length} tested, {works} answered");
        }
    }

    /// <summary>False: nobody has answered, so nothing was changed.</summary>
    private bool UseOnly(IReadOnlyCollection<BridgeLine> answered)
    {
        if (answered.Count == 0)
        {
            terminal.Warn("Your choice of bridges stays as it was.");
            return false;
        }

        data.Bridges.Update(own => ScanOrder.OnlyThese(answered, own));
        data.Settings.Update(settings => settings.With(SettingsRegistry.Bridges, BridgeUse.Own));
        Tell($"From now on connect uses only the bridges that answered ({answered.Count}). Other bridges of your own are kept and switched off. With --bridge-source auto it uses all lists again.");
        return true;
    }

    private void Tell(string line)
    {
        if (isJson) terminal.Warn(line);
        else terminal.Say(line);
    }

    private int Refuse(string why)
    {
        terminal.Warn(why);
        return Failure;
    }
}
