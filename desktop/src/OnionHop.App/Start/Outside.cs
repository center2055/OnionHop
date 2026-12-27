using OnionHop.Core.Connecting;
using OnionHop.Core.Import;
using OnionHop.Core.Net;
using OnionHop.Core.Runtime;
using OnionHop.Core.Storage;
using OnionHop.Platform;

namespace OnionHop.App.Start;

/// <summary>What Home asks of this computer and of the internet. In a test nothing of it does anything.</summary>
/// <param name="System">Some sentences are not the same on every system.</param>
/// <param name="Ask">Sends a question to a website, on a way that is always named.</param>
/// <param name="OpenWebsite">In the browser of the user.</param>
/// <param name="OpenSystemPage">Settings of the system.</param>
/// <param name="CloseOldVersion">Ends an OnionHop 3 that is open. Done when it is gone.</param>
/// <param name="Report">For somebody who asks for help. Without anything that could hurt them.</param>
/// <param name="CommandForRights">For a terminal, where there is nobody who could ask for the password.</param>
/// <param name="ProgramFolder">Where OnionHop lies.</param>
/// <param name="BridgeProgram">The program that a firewall has to let out.</param>
/// <param name="DataFolder">The folder with the settings.</param>
/// <param name="Version">Of this OnionHop, as in the tag of its release.</param>
/// <param name="First">What this start is.</param>
internal sealed record Outside(
    SystemKind System,
    AskWeb Ask,
    Action<Uri> OpenWebsite,
    Action<SystemPage> OpenSystemPage,
    Func<Task> CloseOldVersion,
    Func<Snapshot, string> Report,
    string CommandForRights,
    string ProgramFolder,
    string BridgeProgram,
    string DataFolder,
    string Version,
    FirstOpening First);

/// <param name="IsNew">The first questions were never answered here, and nobody comes from 3.x.</param>
/// <param name="Taken">What came from 3.x just now.</param>
internal sealed record FirstOpening(bool IsNew, ImportReport? Taken)
{
    /// <summary>While the files cannot be read, nobody knows whether this user is new.</summary>
    /// <param name="data">After the import.</param>
    /// <param name="taken">What the import has brought.</param>
    public static FirstOpening Of(UserData data, ImportReport? taken) => new(data.ClosedFiles.IsEmpty && !data.Settings.Current.HasAnswered, taken);
}
