using System.Runtime.Versioning;
using OnionHop.Tunnel;

namespace OnionHop.Helper.Linux;

/// <summary>
/// The AppImage and the archives lie in folders of the user. So the helper that he has just allowed copies itself and the
/// tunnel program to a place where only root can write, and goes on from there. That is the same process, so nobody is asked
/// twice.
/// </summary>
[SupportedOSPlatform("linux")]
internal static class LinuxInstall
{
    /// <summary>The file from which this process was really started, also if somebody has replaced it by now.</summary>
    private const string ThisProgram = "/proc/self/exe";

    private const UnixFileMode ForEverybody =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute;

    public static bool IsNeeded(string self, LinuxFolders places) => Path.GetDirectoryName(self) is var folder && folder != places.Package && folder != places.CoreOfThisVersion;

    /// <exception cref="IOException">It cannot be copied or started.</exception>
    /// <exception cref="HelperException">The tunnel program beside this one is not the one that belongs to this version.</exception>
    public static void CopyAndBecome(string self, LinuxFolders places, HelperStart start)
    {
        var computer = new LinuxComputer(self, places, new LinuxTools(), []);
        LinuxParts.CoreFor(Path.GetDirectoryName(self)!, places, computer).Prepare();

        // A helper that runs keeps the old file, so this one gets a name of its own first.
        var helper = Path.Combine(places.CoreOfThisVersion, LinuxFolders.HelperName);
        var copy = $"{helper}.{Environment.ProcessId}.new";
        File.Copy(ThisProgram, copy, overwrite: true);
        File.SetUnixFileMode(copy, ForEverybody);
        File.Move(copy, helper, overwrite: true);
        LinuxNative.Become(helper, start.Arguments);
    }
}
