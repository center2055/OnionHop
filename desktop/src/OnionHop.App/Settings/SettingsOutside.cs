using System.Collections.Immutable;
using Avalonia.Controls;
using OnionHop.Core.Import;
using OnionHop.Core.Runtime;

namespace OnionHop.App.Settings;

/// <summary>What the settings ask of this computer. In a test nothing of it touches a real file.</summary>
/// <param name="System">Decides which settings count.</param>
/// <param name="ImportAgain">Reads the files of OnionHop 3 once more. Null: there are none.</param>
/// <param name="SaveFile">Asks for a place and writes the text there. Null: the user has changed their mind. The text is the name to begin with.</param>
/// <param name="OpenFile">Asks for a file and reads it. Null: the user has changed their mind.</param>
/// <param name="DeleteStored">Deletes everything that OnionHop has saved for this user. What another program holds stays.</param>
/// <param name="ForgetLog">Empties the list of what happened last.</param>
internal sealed record SettingsOutside(
    SystemKind System,
    Func<Task<ImportReport?>> ImportAgain,
    Func<TopLevel, string, string, Task<bool?>> SaveFile,
    Func<TopLevel, Task<string?>> OpenFile,
    Func<ImmutableArray<string>> DeleteStored,
    Action ForgetLog);
