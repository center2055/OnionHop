using OnionHop.Core;
using OnionHop.Core.Connecting;
using OnionHop.Platform.Linux;

namespace OnionHop.Platform;

/// <summary>
/// The folder of the user in which the engines run: below %LOCALAPPDATA%, ~/.local/share or ~/Library/Application Support.
/// It is the same as in 3.x, because firewalls know the programs there (#74).
/// </summary>
public static class ProgramsFolder
{
    /// <param name="preview">Previews have a folder of their own, so nothing mixes with an installed 3.x.</param>
    public static string Of(bool preview)
    {
        var data = RunAsRoot.DataFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify);
        // A service without HOME. A relative path would put the programs wherever it was started.
        if (data.Length == 0) throw new ReasonException(new Reason(ReasonCode.EngineMissing, "The system names no folder for the data of this user"));
        return Path.Combine(data, preview ? Contracts.Folders.PreviewData : Contracts.Folders.Data);
    }
}
