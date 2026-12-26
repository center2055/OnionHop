using System.Collections.Immutable;
using System.Text;
using System.Text.Json;

namespace OnionHop.Platform.Proxy;

/// <summary>What stood in a setting before, and what we have written there.</summary>
internal sealed record NotedValue(string Place, string Part, string Name, string? Before, string? Own);

/// <summary>
/// The note about what was set before, on the disk before anything is changed. So a crash or a power cut can be undone at
/// the next start.
/// The file is held open as long as the proxy is set, and the system lets go of it when the program ends in whatever way.
/// So an OnionHop that runs is told apart from one that has crashed.
/// </summary>
internal sealed class ProxyNote : IDisposable
{
    private readonly FileStream _file;

    private ProxyNote(FileStream file)
    {
        _file = file;
        Values = Read(file);
    }

    public ImmutableArray<NotedValue> Values { get; private set; }

    /// <summary>Null: an OnionHop that is running holds it.</summary>
    /// <exception cref="IOException">It cannot be written, for example because OnionHop once ran as root.</exception>
    public static ProxyNote? TryOpen(string path)
    {
        var options = new FileStreamOptions { Mode = FileMode.OpenOrCreate, Access = FileAccess.ReadWrite, Share = FileShare.None };

        // The proxy of a company can have a name and a password in it.
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            return new ProxyNote(new FileStream(path, options));
        }
        catch (IOException error) when (IsInUse(error))
        {
            return null;
        }
        catch (UnauthorizedAccessException error)
        {
            throw new IOException(error.Message, error);
        }
    }

    /// <summary>Comes back when the disk has it.</summary>
    public void Add(ImmutableArray<NotedValue> values)
    {
        if (values.IsEmpty) return;

        // One line for each, so that a line that was cut off by a power cut does not harm the others.
        _file.Seek(0, SeekOrigin.End);
        _file.Write(Encoding.UTF8.GetBytes(string.Concat(values.Select(value => JsonSerializer.Serialize(value) + "\n"))));
        _file.Flush(flushToDisk: true);
        Values = [.. Values, .. values];
    }

    /// <summary>
    /// Forgets all others. The file stays even when it is empty: deleting it could hit the note that another OnionHop is
    /// writing just then.
    /// </summary>
    public void KeepOnly(ImmutableArray<NotedValue> values)
    {
        _file.SetLength(0);
        Values = [];
        Add(values);
        _file.Flush(flushToDisk: true);
    }

    public void Dispose() => _file.Dispose();

    private static ImmutableArray<NotedValue> Read(FileStream file)
    {
        var bytes = new byte[file.Length];
        file.ReadExactly(bytes);
        var values = ImmutableArray.CreateBuilder<NotedValue>();
        foreach (var line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                if (JsonSerializer.Deserialize<NotedValue>(line) is { Place: not null, Part: not null, Name: not null } value) values.Add(value);
            }
            catch (JsonException)
            {
                // The line was never finished, so what it is about was never changed.
            }
        }

        return values.ToImmutable();
    }

    /// <summary>.NET has no exception of its own for this. The numbers are those of Windows, Linux and macOS.</summary>
    private static bool IsInUse(IOException error) => error.HResult is unchecked((int)0x80070020) or 11 or 35;
}
