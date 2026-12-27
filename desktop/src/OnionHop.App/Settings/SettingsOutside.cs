using System.Collections.Immutable;
using OnionHop.Core.Import;
using OnionHop.Core.Runtime;

namespace OnionHop.App.Settings;

/// <summary>What the settings ask of this computer. In a test nothing of it touches a real file.</summary>
/// <param name="System">Decides which settings count.</param>
/// <param name="ImportAgain">Reads the files of OnionHop 3 once more. Null: there are none.</param>
/// <param name="DeleteStored">Deletes everything that OnionHop has saved for this user. What another program holds stays.</param>
internal sealed record SettingsOutside(
    SystemKind System,
    Func<Task<ImportReport?>> ImportAgain,
    Func<ImmutableArray<string>> DeleteStored);
