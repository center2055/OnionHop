using System.Collections.Immutable;
using System.Diagnostics;
using OnionHop.Core.Log;

namespace OnionHop.Core.Computer;

/// <summary>What a connection needs from the computer it runs on. OnionHop.Platform gives the real one.</summary>
public sealed record ComputerParts(
    // Holds the folders tor and artihop as they come with OnionHop.
    string Package,
    // Where the engines run, see ProgramsFolder.
    string Programs,
    ISystemProxy SystemProxy,
    INetworkFacts Network,
    // Whether any program on this computer listens at a port.
    Func<int, bool> IsListening,
    Func<bool> IsOldVersionOpen,
    // The languages that it is set to, with their region, such as fa-IR. They say something about the country.
    ImmutableArray<string> Languages,
    // The file of OnionHop itself as it was started. The tunnel lets it out past Tor.
    string OwnProgram,
    // The same file by its real path, without links and as the disk writes it.
    Func<string, string> RealPath,
    // Whether the program that blocks the internet is here. Asked before each connect, because it can be installed meanwhile.
    Func<bool> CanBlock,
    // Makes the system end a program together with OnionHop. Null where it cannot do that.
    Func<Process, IDisposable>? TieToUs,
    TimeProvider Time,
    // Takes any text and cleans it before anybody can see it.
    Action<string> Log)
{
    /// <summary>Null: nobody ever wants more lines than usual.</summary>
    public LogDetail? Detail { get; init; }
}
