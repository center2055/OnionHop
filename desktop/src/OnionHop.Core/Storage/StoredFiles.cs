using System.Collections.Immutable;

namespace OnionHop.Core.Storage;

/// <summary>
/// Everything that V4 writes for a user. The same folders can hold the files of 3.x, so only our own names are ever deleted.
/// The note about the system proxy is not among them: it is only there while the proxy still has to be put back.
/// </summary>
public static class StoredFiles
{
    internal static ImmutableArray<string> Names { get; } =
    [
        Contracts.SettingsFiles.Preferences, Contracts.SettingsFiles.Bridges, Contracts.SettingsFiles.Networks, Contracts.SettingsFiles.PublicBridges,
        Contracts.SettingsFiles.OnionAddresses, Contracts.SettingsFiles.WindowState, Contracts.SettingsFiles.Secrets, Contracts.SettingsFiles.NewestVersion,
        Contracts.SettingsFiles.Relays, Contracts.SettingsFiles.CrashReport,
    ];

    /// <summary>Only after everything is saved, or a last save brings a file back.</summary>
    /// <param name="settingsFolder">Of the user.</param>
    /// <param name="programsFolder">Where the engines run and have what they remember.</param>
    /// <returns>The paths of what another program holds, so that it is still there.</returns>
    public static ImmutableArray<string> Delete(string settingsFolder, string programsFolder)
    {
        var left = ImmutableArray.CreateBuilder<string>();
        foreach (var file in Names.SelectMany(SafeFile.AllOf).Append(FolderLock.Name)) Try(Path.Combine(settingsFolder, file), File.Delete);
        foreach (var folder in TorDataIn(programsFolder).Append(Path.Combine(settingsFolder, Contracts.Folders.SiteLists))) Try(folder, path => Directory.Delete(path, recursive: true));
        return left.ToImmutable();

        void Try(string path, Action<string> delete)
        {
            try
            {
                delete(path);
            }
            catch (DirectoryNotFoundException)
            {
                // Nothing was ever written.
            }
            catch (Exception error) when (SafeFile.IsFromDisk(error))
            {
                left.Add(path);
            }
        }
    }

    /// <summary>An OnionHop that runs beside another one has a folder with a number.</summary>
    private static IEnumerable<string> TorDataIn(string programsFolder) => !Directory.Exists(programsFolder) ? [] :
        Directory.GetDirectories(programsFolder, Contracts.Folders.TorData + "*")
            .Where(folder => Path.GetFileName(folder) is var name && (name == Contracts.Folders.TorData || name.StartsWith(Contracts.Folders.TorData + "-", StringComparison.Ordinal)));
}
