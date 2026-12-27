using System.Runtime.InteropServices;
using OnionHop.Core;

namespace OnionHop.Cli;

/// <summary>
/// Ctrl+C and Ctrl+Break, systemd and Docker (SIGTERM), a closed window or a lost SSH session (SIGHUP). .NET would end the
/// process on the spot and leave the proxy of the system pointing at nothing (#89, 3.13). The first one asks to end, the
/// second one ends.
/// </summary>
/// <param name="say">Gets a line for the user.</param>
/// <param name="endNow">Ends the process with this code.</param>
internal sealed class StopSignals(Action<string> say, Action<int> endNow) : IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly List<PosixSignalRegistration> _registrations = [];
    private int _count;

    public CancellationToken Token => _stop.Token;

    public void Listen()
    {
        foreach (var signal in new[] { PosixSignal.SIGINT, PosixSignal.SIGQUIT, PosixSignal.SIGTERM, PosixSignal.SIGHUP })
        {
            _registrations.Add(PosixSignalRegistration.Create(signal, OnSignal));
        }
    }

    public void OnSignal(PosixSignalContext context)
    {
        context.Cancel = true;
        var name = context.Signal switch
        {
            PosixSignal.SIGINT => "Ctrl+C",
            PosixSignal.SIGQUIT when OperatingSystem.IsWindows() => "Ctrl+Break",
            var signal => signal.ToString(),
        };
        if (Interlocked.Increment(ref _count) > 1)
        {
            say($"A second {name}: OnionHop ends now. If the proxy of the system is still set then, `{Contracts.Programs.ShortName} disconnect` takes it away.");
            endNow(Contracts.ExitCodes.Stopped);
            return;
        }

        // First the stop, and not on this thread: a console that stands still must not keep the connection.
        _ = _stop.CancelAsync();
        say($"{name} received. Stopping...");

        // Windows ends the process as soon as this returns. The rest of the program needs that time, and it ends us.
        if (OperatingSystem.IsWindows() && context.Signal is PosixSignal.SIGTERM or PosixSignal.SIGHUP) Thread.Sleep(Timeout.Infinite);
    }

    public void Dispose()
    {
        // On Windows this would wait for the sleep above.
        if (OperatingSystem.IsWindows()) return;
        foreach (var registration in _registrations) registration.Dispose();
        _stop.Dispose();
    }
}
