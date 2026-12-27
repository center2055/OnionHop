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
    private const string LastGood = ".last-good";
    private const string Broken = ".broken";
    private const string New = ".new";

    private readonly string _lastGood = path + LastGood;
    private readonly string _broken = path + Broken;
    private bool _isKnown;

    public string Name { get; } = Path.GetFileName(path);

    /// <summary>What files throw when the disk, another program or the rights are in the way.</summary>
    public static bool IsFromDisk(Exception error) => error is IOException or UnauthorizedAccessException;

    /// <summary>The names of everything that can lie on the disk for one file.</summary>
    public static IEnumerable<string> AllOf(string name) => [name, name + New, name + LastGood, name + Broken];

    /// <summary>Whether a damaged file was found since the program runs.</summary>
    public bool WasDamaged { get; private set; }

    /// <summary>It is there and cannot be opened right now: another program holds it, or it belongs to somebody else.</summary>
    public bool IsClosed
    {
        get
        {
            try
            {
                if (File.Exists(path)) File.OpenRead(path).Dispose();
                return false;
            }
            catch (Exception error) when (IsFromDisk(error))
            {
                return true;
            }
        }
    }

    /// <summary>
    /// Null: there is no file, nothing of it can be read any more, or it was damaged while the program runs. Then the program
    /// knows more than the copy. A damaged one is put aside.
    /// </summary>
    /// <param name="parse">Gives null for a damaged text.</param>
    /// <exception cref="IOException">The file is there, but cannot be read right now.</exception>
    /// <exception cref="UnauthorizedAccessException">The file belongs to somebody else.</exception>
    public T? Read<T>(Func<string, T?> parse) where T : class
    {
        // Without the file the copy does not count: deleting it is what people do to start again.
        if (!File.Exists(path)) return null;
        if (parse(File.ReadAllText(path)) is { } content)
        {
            _isKnown = true;
            return content;
        }

        WasDamaged = true;
        var copy = File.Exists(_lastGood) ? File.ReadAllText(_lastGood) : null;
        var before = copy is null ? null : parse(copy);
        log($"{Name} was damaged. {(before is null ? "There is no good copy of it" : "It gets the content before the last change")}, and the damaged one is kept.");
        try
        {
            if (before is null) File.Move(path, _broken, overwrite: true);
            else Swap(copy!, _broken);
        }
        catch (Exception error) when (IsFromDisk(error))
        {
            // A full disk is a good reason for a damaged file. The good copy still counts, and the next start tries again.
            log($"{Name} could not be repaired ({error.GetType().Name}).");
        }

        // The copy of a secret file has the newest content.
        return _isKnown && !isSecret ? null : before;
    }

    /// <summary>Comes back when the disk has it.</summary>
    /// <exception cref="IOException">It could not be written, for example because the disk is full. The old file is still there.</exception>
    /// <exception cref="UnauthorizedAccessException">The folder cannot be written to.</exception>
    public void Write(string text)
    {
        if (File.Exists(path) && File.ReadAllText(path) == text) return;
        Swap(text, isSecret ? null : _lastGood);

        // Whoever removes a password does not expect it in a second file.
        if (isSecret) File.Copy(path, _lastGood, overwrite: true);
        _isKnown = true;
    }

    /// <summary>At every moment there is a whole file with this name or a good copy of it, also if the power fails in between.</summary>
    /// <param name="text">The new content.</param>
    /// <param name="old">Where the old content goes. Null: nowhere.</param>
    private void Swap(string text, string? old)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };

        // Set while the file is made, so there is no moment in which others can read it.
        if (isSecret && !OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using (var file = new FileStream(path + New, options))
        {
            file.Write(Encoding.UTF8.GetBytes(text));
            file.Flush(flushToDisk: true);
        }

        if (old is not null && File.Exists(path)) File.Copy(path, old, overwrite: true);
        File.Move(path + New, path, overwrite: true);
    }
}
