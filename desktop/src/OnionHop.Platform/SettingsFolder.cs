using OnionHop.Core;

namespace OnionHop.Platform;

/// <summary>The folder with the settings of the user: in %APPDATA%, ~/.config or ~/Library/Application Support, as in 3.x.</summary>
public static class SettingsFolder
{
    /// <param name="preview">Previews have a folder of their own, so nothing mixes with an installed 3.x.</param>
    public static string Of(bool preview)
    {
        // Asked without "does it exist": for a folder that is missing .NET would give an empty text.
        var data = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify);

        // A service without a home. A relative path would put the settings wherever it was started.
        if (data.Length == 0) throw new DirectoryNotFoundException("The system names no folder for the settings of this user.");
        return Path.Combine(data, preview ? Contracts.Folders.PreviewData : Contracts.Folders.Data);
    }
}
