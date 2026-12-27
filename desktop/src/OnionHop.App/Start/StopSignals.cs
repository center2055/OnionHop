using System.Runtime.InteropServices;

namespace OnionHop.App.Start;

/// <summary>
/// Linux and macOS end a program with a signal: at the end of a session, from systemd, with Ctrl+C in a terminal. Without
/// this .NET ends at once and leaves the system proxy pointing at nothing (#89).
/// </summary>
/// <param name="end">Undoes everything.</param>
/// <param name="leave">Ends the program after that.</param>
/// <param name="endNow">Ends it at once.</param>
internal sealed class StopSignals(Func<Task> end, Action leave, Action endNow) : IDisposable
{
    private readonly List<PosixSignalRegistration> _registrations = [];
    private int _interrupts;

    public void Listen()
    {
        foreach (var signal in new[] { PosixSignal.SIGTERM, PosixSignal.SIGHUP, PosixSignal.SIGINT })
        {
            _registrations.Add(PosixSignalRegistration.Create(signal, context =>
            {
                context.Cancel = true;

                // Each signal has a thread of its own, so a second one still gets through.
                TakeAsync(context.Signal).GetAwaiter().GetResult();
            }));
        }
    }

    /// <summary>Whoever presses Ctrl+C a second time does not want to wait.</summary>
    public async Task TakeAsync(PosixSignal signal)
    {
        if (signal == PosixSignal.SIGINT && Interlocked.Increment(ref _interrupts) > 1)
        {
            endNow();
            return;
        }

        await end();
        leave();
    }

    public void Dispose()
    {
        foreach (var registration in _registrations) registration.Dispose();
    }
}
