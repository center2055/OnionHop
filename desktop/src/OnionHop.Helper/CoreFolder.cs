using System.Security.Cryptography;
using OnionHop.Tunnel;

namespace OnionHop.Helper;

/// <summary>
/// The folder from which the tunnel program is started. Everybody can read it, only administrators can write there, and
/// each version of OnionHop has its own inside, so that no version uses or replaces the file of another one. The setup
/// fills it. Packages without a setup leave it to the helper, which copies the file from beside itself.
/// </summary>
internal sealed class CoreFolder(
    string root,
    Version version,
    string source,
    // Names and checksums, from TrustedPrograms.
    IReadOnlyDictionary<string, string> programs,
    string programName,
    IComputer computer)
{
    private const string Removed = ".removed";

    private readonly string _folder = Path.Combine(root, version.ToString());

    public string Program => Path.Combine(_folder, programName);

    /// <summary>Ends what a dead helper has left running, of this version or another one.</summary>
    public void EndPrograms() => computer.EndPrograms(root, programName);

    /// <summary>Compares before every start, not only when the file is new.</summary>
    /// <exception cref="HelperException">The file is missing, or it is another one.</exception>
    public void Prepare()
    {
        computer.ProtectFolder(root, othersMayRead: true);
        computer.ProtectFolder(_folder, othersMayRead: true);
        foreach (var (name, checksum) in programs)
        {
            var file = Path.Combine(_folder, name);
            if (!IsRight(file, checksum)) Copy(Path.Combine(source, name), file, checksum);
        }
    }

    /// <summary>
    /// Of older versions that do not run. Newer ones stay, because an old portable version can be started beside them.
    /// </summary>
    public void RemoveOlderVersions()
    {
        foreach (var folder in Directory.EnumerateDirectories(root))
        {
            try
            {
                var name = Path.GetFileName(folder);
                if (Version.TryParse(name, out var other) && other < version)
                {
                    // Windows refuses this while one of its programs runs. Deleted at once, half of the folder could be gone.
                    Directory.Move(folder, folder + Removed);
                    Directory.Delete(folder + Removed, recursive: true);
                }
                else if (name.EndsWith(Removed, StringComparison.Ordinal))
                {
                    Directory.Delete(folder, recursive: true);
                }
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
