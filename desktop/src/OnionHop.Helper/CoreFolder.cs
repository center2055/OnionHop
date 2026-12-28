using System.Security.Cryptography;
using OnionHop.Tunnel;

namespace OnionHop.Helper;

/// <summary>
/// The folder from which the tunnel program is started. Everybody can read it, only administrators can write there, and
/// each version of OnionHop has its own inside, so that no version uses or replaces the file of another one. The setup
/// fills it. Packages without a setup leave it to the helper, which copies the file from beside itself.
/// </summary>
internal sealed class CoreFolder(
    // Holds the folders of all versions.
    string root,
    string folder,
    string source,
    // Names and checksums, from TrustedPrograms.
    IReadOnlyDictionary<string, string> programs,
    string programName,
    IComputer computer)
{
    /// <summary>A setup leaves it in the folder of its version. Only a setup removes that folder again.</summary>
    public const string SetupMark = "of-the-setup.txt";

    private const UnixFileMode ForEverybody =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute;

    public CoreFolder(string root, Version version, string source, IReadOnlyDictionary<string, string> programs, string programName, IComputer computer)
        : this(root, Path.Combine(root, version.ToString()), source, programs, programName, computer)
    {
    }

    public string Program => Path.Combine(folder, programName);

    /// <summary>A package of the system has put the programs where only root can write. They are used from there.</summary>
    private bool IsFromPackage => folder == source;

    /// <summary>Ends what a dead helper has left running, of this version or another one.</summary>
    public void EndPrograms() => computer.EndPrograms(root, programName);

    /// <summary>Compares before every start, not only when the file is new.</summary>
    /// <exception cref="HelperException">The file is missing, or it is another one.</exception>
    public void Prepare()
    {
        if (!programs.ContainsKey(programName)) throw new HelperException(HelperProblem.CoreNotTrusted, $"This version knows no checksum for {programName}.");
        if (!IsFromPackage)
        {
            computer.ProtectFolder(root, othersMayRead: true);
            computer.ProtectFolder(folder, othersMayRead: true);
        }

        foreach (var (name, checksum) in programs)
        {
            var file = Path.Combine(folder, name);
            if (!IsRight(file, checksum)) Copy(Path.Combine(source, name), file, checksum);
        }
    }

    /// <summary>
    /// Of older versions that do not run and that no setup has installed. Newer ones stay, because an old portable version can be
    /// started beside them.
    /// </summary>
    public void RemoveOlderVersions()
    {
        if (IsFromPackage || !Version.TryParse(Path.GetFileName(folder), out var version)) return;
        foreach (var older in Directory.EnumerateDirectories(root).Where(older => Version.TryParse(Path.GetFileName(older), out var other) && other < version && !File.Exists(Path.Combine(older, SetupMark))))
        {
            try
            {
                // No system lets somebody write to a program that runs. Without this look half of the folder would be gone.
                foreach (var file in Directory.EnumerateFiles(older, "*", SearchOption.AllDirectories)) new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose();
                Directory.Delete(older, recursive: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // In use. The next start tries again.
            }
        }
    }

    /// <summary>
    /// Compared twice: a wrong file never gets into the folder, and between the first look and the copy the user's own
    /// file could have changed.
    /// </summary>
    private static void Copy(string from, string to, string checksum)
    {
        var name = Path.GetFileName(to);
        if (!File.Exists(from)) throw new HelperException(HelperProblem.CoreNotTrusted, $"{name} is missing or was changed, and there is no other copy of it.");
        if (!IsRight(from, checksum)) throw new HelperException(HelperProblem.CoreNotTrusted, $"{name} is not the file that belongs to this version.");

        var copy = to + ".new";
        File.Copy(from, copy, overwrite: true);

        // An archive can have lost the right to start it.
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(copy, ForEverybody);
        if (!IsRight(copy, checksum))
        {
            File.Delete(copy);
            throw new HelperException(HelperProblem.CoreNotTrusted, $"{name} has changed while it was copied.");
        }

        File.Move(copy, to, overwrite: true);
    }

    private static bool IsRight(string file, string checksum)
    {
        if (!File.Exists(file)) return false;
        using var content = File.OpenRead(file);
        return Convert.ToHexStringLower(SHA256.HashData(content)) == checksum;
    }
}
