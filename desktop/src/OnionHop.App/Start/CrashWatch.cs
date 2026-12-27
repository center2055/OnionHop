using OnionHop.App.Logs;
using OnionHop.Core.Log;

namespace OnionHop.App.Start;

/// <summary>
/// What happens when OnionHop crashes. It is there before the files of the user are opened, because an unusual computer makes
/// itself felt right there.
/// </summary>
/// <param name="folder">The settings folder. It does not have to exist yet.</param>
/// <param name="redactor">People post the report in public.</param>
/// <param name="time">For the time in the report.</param>
internal sealed class CrashWatch(string folder, Redactor redactor, TimeProvider time)
{
    /// <summary>The last of them stand in the report.</summary>
    public LogBook Lines { get; } = new(redactor, time);

    /// <summary>Null: there is no connection yet that would have to be undone.</summary>
    public Ending? Ending { get; set; }

    /// <summary>The report comes last, so that nothing keeps Tor and the system proxy. The program ends after it.</summary>
    /// <param name="error">What nobody has caught.</param>
    public void Take(Exception error)
    {
        Ending?.RunAsync().Wait();
        CrashReport.Save(folder, CrashReport.Of(error, time.GetUtcNow(), Lines.Last(), redactor));
    }
}
