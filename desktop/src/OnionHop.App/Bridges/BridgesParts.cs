using OnionHop.App.Start;
using OnionHop.Core.Bridges;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;
using OnionHop.Core.Storage;
using OnionHop.Platform;

namespace OnionHop.App.Bridges;

/// <summary>What the page Bridges needs from the rest of the app.</summary>
/// <param name="System">Some sentences are not the same on every system.</param>
/// <param name="Settings">What the user has chosen.</param>
/// <param name="Own">Their list.</param>
/// <param name="Connection">Asks Tor, loads lists and tests.</param>
/// <param name="Files">Those that the user chooses. Asked for only when they are needed, because the window comes later.</param>
/// <param name="OpenFronts">Opens the page Settings where the front addresses are.</param>
/// <param name="OpenSystemPage">Settings of the system.</param>
/// <param name="Copy">Puts a text on the clipboard. False: another program holds it.</param>
/// <param name="Time">For the dates in the list and for pauses.</param>
/// <param name="Post">Runs something on the thread of the window, later.</param>
/// <param name="Log">Gets what went wrong, and never a bridge.</param>
internal sealed record BridgesParts(
    SystemKind System,
    Store<AppSettings> Settings,
    Store<OwnBridges> Own,
    IConnection Connection,
    Func<ITextFiles> Files,
    Action OpenFronts,
    Action<SystemPage> OpenSystemPage,
    Func<string, Task<bool>> Copy,
    TimeProvider Time,
    Action<Action> Post,
    Action<string> Log);
