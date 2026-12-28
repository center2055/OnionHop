using System.Diagnostics;
using OnionHop.Core.Log;
using OnionHop.Core.Runtime;

namespace OnionHop.Core.Engines;

/// <summary>What every engine needs from outside.</summary>
public sealed record EngineParts(
    EngineFolders Folders,
    // Makes the system end a program together with OnionHop. Null where it cannot do that.
    Func<Process, IDisposable>? TieToUs,
    TimeProvider Time,
    // Gets lines that are cleaned already.
    Action<string> Log)
{
    /// <summary>Null: nobody ever wants more lines than usual.</summary>
    public LogDetail? Detail { get; init; }

    /// <summary>Whether a tunnel stands that asks Tor for the names. Null: there never is one.</summary>
    public Func<bool>? HasTunnel { get; init; }
}
