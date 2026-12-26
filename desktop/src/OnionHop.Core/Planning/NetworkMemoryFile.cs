using System.Text;

namespace OnionHop.Core.Planning;

/// <summary>
/// Keeps the memory on the disk. It is a help and nothing more: a file that cannot be read is an empty memory, and one that
/// cannot be written costs only the memory. Neither may disturb a connection.
/// </summary>
internal sealed class NetworkMemoryFile(string path)
{
    /// <summary>A damaged file is set aside, so that the next save does not destroy what somebody may still want to look at.</summary>
    public NetworkMemory Load()
    {
        try
        {
            if (!File.Exists(path)) return NetworkMemory.Empty;
            if (NetworkMemory.Parse(File.ReadAllText(path)) is { } memory) return memory;
            File.Move(path, path + ".broken", overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Read again at the next start.
        }

        return NetworkMemory.Empty;
    }

    /// <summary>Writes a second file and swaps, so that a power cut leaves the old or the new content. False if it did not work.</summary>
    public bool Save(NetworkMemory memory)
    {
        var next = path + ".new";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            using (var file = File.Create(next))
            {
                file.Write(Encoding.UTF8.GetBytes(memory.ToJson()));
                file.Flush(flushToDisk: true);
            }

            File.Move(next, path, overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
