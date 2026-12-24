using System.Globalization;
using FakeTor.Scripts;

namespace FakeTor;

/// <summary>Plays the steps of a script and remembers how far the start is.</summary>
internal sealed class ScriptPlayer(FakeTorProcess tor)
{
    private static readonly BootstrapPhase RelaysKnown = BootstrapPhase.ByTag["requesting_descriptors"];
    private static readonly BootstrapPhase CircuitsPossible = BootstrapPhase.ByTag["enough_dirinfo"];
    private static readonly BootstrapPhase FirstAnswer = BootstrapPhase.ByTag["handshake_done"];
    private static readonly BootstrapPhase Done = BootstrapPhase.ByTag["done"];

    private BootstrapPhase _phase = BootstrapPhase.ByTag["starting"];

    /// <summary>The last message about the start, as status/bootstrap-phase gives it.</summary>
    public string LastMessage { get; private set; } = "NOTICE " + BootstrapPhase.ByTag["starting"];

    public bool NetworkIsLive { get; private set; }

    public bool HasEnoughDirInfo => _phase.Percent >= CircuitsPossible.Percent;

    /// <summary>The list of relays is good from an hour ago until two hours from now. Null as long as Tor has none.</summary>
    public DateTimeOffset? ListTime { get; private set; }

    public async Task PlayAsync(IEnumerable<ScriptStep> steps, CancellationToken cancel)
    {
        foreach (var step in steps)
        {
            if (step is Pause pause)
                await Task.Delay(pause.Time, tor.Time, cancel);
            else if (step is Phase phase)
                await GoToAsync(phase, cancel);
            else
                Play(step);
        }
    }

    private void Play(ScriptStep step)
    {
        switch (step)
        {
            case Problem problem:
                Report(problem);
                break;
            case ClockSkew skew:
                Report(skew);
                break;
            case NetworkLiveness liveness:
                SetLiveness(liveness.Up);
                break;
            case LogLine line:
                tor.Log.Write(line.Level, line.Text);
                break;
            case ControlEvent e:
                tor.Raise(e.Type, e.Text);
                break;
            case Crash crash:
                tor.End(crash.ExitCode, tidy: false);
                break;
        }
    }

    private async Task GoToAsync(Phase step, CancellationToken cancel)
    {
        await tor.Network.WaitUntilOnAsync(cancel);
        var phase = BootstrapPhase.ByTag[step.Tag];
        phase = phase with { Percent = step.Percent ?? phase.Percent };
        if (phase.Percent > 0 && tor.Config.BridgeWithoutTransport is { } bridge)
        {
            // Whatever the script says: with this torrc no Tor would ever get further.
            tor.Log.Warn($"We were supposed to connect to bridge '{bridge.Address}' using pluggable transport '{bridge.Transport}', but we can't find a "
                + $"pluggable transport proxy supporting '{bridge.Transport}'. This can happen if you haven't provided a ClientTransportPlugin line, or if "
                + "your pluggable transport proxy stopped running.");
            Report(new Problem("Can't connect to bridge", "PT_MISSING"));
            await tor.Network.WaitUntilAsync(() => tor.Config.BridgeWithoutTransport is null, cancel);
        }
        lock (tor.Gate)
        {
            if (phase.Percent >= FirstAnswer.Percent)
                SetLiveness(true);
            if (phase.Percent >= RelaysKnown.Percent)
                ListTime ??= tor.Time.GetUtcNow();
            if (!HasEnoughDirInfo && phase.Percent >= CircuitsPossible.Percent)
                tor.Raise("STATUS_CLIENT", "NOTICE ENOUGH_DIR_INFO");
            if (phase.Percent == Done.Percent)
                tor.Network.BecomeReady();
            _phase = phase;
            LastMessage = $"NOTICE {phase}";
            tor.Log.Notice($"Bootstrapped {phase.Percent}% ({phase.Tag}): {phase.Summary}");
            tor.Raise("STATUS_CLIENT", LastMessage);
            if (phase.Percent == Done.Percent)
                tor.Raise("STATUS_CLIENT", "NOTICE CIRCUIT_ESTABLISHED");
        }
    }

    private void Report(Problem problem)
    {
        string recommendation = problem.Serious ? "warn" : "ignore";
        var (print, address) = FirstHop();
        lock (tor.Gate)
        {
            LastMessage = $"WARN {_phase} WARNING=\"{problem.Warning}\" REASON={problem.Reason} COUNT={problem.Count} "
                + $"RECOMMENDATION={recommendation} HOSTID=\"{print}\" HOSTADDR=\"{address}\"";
            tor.Raise("STATUS_CLIENT", LastMessage);
        }
        if (problem.Serious)
            tor.Log.Warn($"Problem bootstrapping. Stuck at {_phase.Percent}% ({_phase.Tag}): {_phase.Summary}. ({problem.Warning}; {problem.Reason}; "
                + $"count {problem.Count}; recommendation {recommendation}; host {print} at {address})");
    }

    private void Report(ClockSkew skew)
    {
        var (_, address) = FirstHop();
        // Not every language writes the minus as Tor does.
        string seconds = skew.Seconds.ToString(CultureInfo.InvariantCulture);
        string side = skew.Seconds < 0 ? "behind" : "ahead";
        string otherSide = skew.Seconds < 0 ? "ahead" : "behind";
        tor.Log.Warn($"Received NETINFO cell with skewed time (OR:{address}): It seems that our clock is {side} by {InWords(skew.Seconds)}, "
            + $"or that theirs is {otherSide}. Tor requires an accurate clock to work: please check your time, timezone, and date settings.");
        tor.Raise("STATUS_GENERAL", $"WARN CLOCK_SKEW SKEW={seconds} SOURCE=OR:{address}");
        Report(new Problem($"Clock skew {seconds} in NETINFO cell from OR", "CLOCK_SKEW"));
    }

    private void SetLiveness(bool up)
    {
        lock (tor.Gate)
        {
            if (NetworkIsLive == up)
                return;
            NetworkIsLive = up;
            tor.Raise("NETWORK_LIVENESS", up ? "UP" : "DOWN");
        }
    }

    /// <summary>The bridge of the torrc, or else the first relay of the script.</summary>
    private (string Print, string Address) FirstHop()
    {
        if (tor.Config.Bridges is [var bridge, ..])
            return (bridge.Fingerprint ?? "?", bridge.Address.ToString());
        var relay = tor.Script.Relays[0];
        return (relay.Fingerprint, $"{relay.Address}:{relay.Port}");
    }

    private static string InWords(int seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Abs((long)seconds));
        return time switch
        {
            { Days: > 0 } => string.Create(CultureInfo.InvariantCulture, $"{time.Days} days, {time.Hours} hours, {time.Minutes} minutes"),
            { Hours: > 0 } => string.Create(CultureInfo.InvariantCulture, $"{time.Hours} hours, {time.Minutes} minutes"),
            { Minutes: > 0 } => string.Create(CultureInfo.InvariantCulture, $"{time.Minutes} minutes, {time.Seconds} seconds"),
            _ => string.Create(CultureInfo.InvariantCulture, $"{time.Seconds} seconds"),
        };
    }
}
