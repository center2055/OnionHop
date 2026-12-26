using System.Text;

namespace OnionHop.Core.Storage;

/// <summary>
/// A text file that is never half written. The content before the last save stays beside it, for the day when a disk or
/// somebody with an editor damages the file.
/// </summary>
/// <param name="path">Beside it can be .new (while it is written), .last-good and .broken.</param>
/// <param name="log">Gets no content.</param>
/// <param name="isSecret">Only the user can read the file, and an old content is not kept.</param>
internal sealed class SafeFile(string path, Action<string> log, bool isSecret = false)
{
    private readonly string _lastGood = path + ".last-good";

    public string Name { get; } = Path.GetFileName(path);

    /// <summary>What files throw when the disk, another program or the rights are in the way.</summary>
    public static bool IsFromDisk(Exception error) => error is IOException or UnauthorizedAccessException;

    /// <summary>Whether a damaged file was found since the program runs.</summary>
    public bool WasDamaged { get; private set; }

    /// <summary>Null: there is no file, or nothing of it can be read any more. A damaged one is put aside.</summary>
    /// <param name="parse">Gives null for a damaged text.</param>
    /// <exception cref="IOException">The file is there, but cannot be read right now.</exception>
    /// <exception cref="UnauthorizedAccessException">The file belongs to somebody else.</exception>
    public T? Read<T>(Func<string, T?> parse) where T : class
    {
        // Without the file the copy does not count: deleting it is what people do to start again.
        if (!File.Exists(path)) return null;
        if (parse(File.ReadAllText(path)) is { } content) return content;

        WasDamaged = true;
        File.Move(path, path + ".broken", overwrite: true);
        var copy = File.Exists(_lastGood) ? File.ReadAllText(_lastGood) : null;
        if (copy is null || parse(copy) is not { } before)
        {
            log($"{Name} was damaged and there is no good copy of it, so it starts again. The damaged one is kept.");
            return null;
        }

        log($"{Name} was damaged. The content before the last change is used, and the damaged one is kept.");
        Write(copy);
        return before;
    }

    /// <summary>Comes back when the disk has it.</summary>
    /// <exception cref="IOException">It could not be written, for example because the disk is full. The old file is still there.</exception>
    /// <exception cref="UnauthorizedAccessException">The folder cannot be written to.</exception>
    public void Write(string text)
    {
        var exists = File.Exists(path);
        if (exists && File.ReadAllText(path) == text) return;

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };

        // Set while the file is made, so there is no moment in which others can read it.
        if (isSecret && !OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using (var file = new FileStream(path + ".new", options))
        {
            file.Write(Encoding.UTF8.GetBytes(text));
            file.Flush(flushToDisk: true);
        }

        if (exists && !isSecret) File.Copy(path, _lastGood, overwrite: true);
        File.Move(path + ".new", path, overwrite: true);

        // Whoever removes a password does not expect it in a second file.
        if (isSecret) File.Copy(path, _lastGood, overwrite: true);
    }
}
