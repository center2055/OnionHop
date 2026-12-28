using OnionHop.Core.Connecting;
using OnionHop.Core.Log;
using OnionHop.Core.Net;
using OnionHop.Core.Storage;
using OnionHop.Tunnel;

namespace OnionHop.Cli;

/// <summary>Everything the commands need from outside. Nothing of it is touched before a command needs it, so help works everywhere.</summary>
internal sealed record CommandLineParts(
    Terminal Terminal,
    // What the user has chosen.
    Func<Task<UserData>> OpenData,
    // Gets a listener for the log, whose lines are cleaned already.
    Func<UserData, Action<string>, OpenConnection> Open,
    // Takes away what an OnionHop that is gone has left on the computer. Null: nothing is left.
    Func<Task<Reason?>> CleanUp,
    // Whether Windows lets only Tor out. Null: this system has no such mode.
    Func<TorOnlyState?> TorOnly,
    Func<IEnumerable<NetworkCard>> Cards,
    // For the errors that nobody has expected.
    Redactor Redactor,
    TimeProvider Time,
    // With the build behind a plus, as .NET writes it.
    string Version);
