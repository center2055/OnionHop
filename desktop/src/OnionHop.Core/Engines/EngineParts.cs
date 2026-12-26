using System.Diagnostics;
using OnionHop.Core.Runtime;

namespace OnionHop.Core.Engines;

/// <summary>What every engine needs from outside.</summary>
public sealed record EngineParts(
    EngineFolders Folders,
    // Makes the system end a program together with OnionHop. Null where it cannot do that.
    Func<Process, IDisposable>? TieToUs,
    TimeProvider Time,
    // Gets lines that are cleaned already.
    Action<string> Log);
