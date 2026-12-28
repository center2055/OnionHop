namespace OnionHop.Platform;

/// <summary>What the first bytes of a file say.</summary>
internal static class ProgramFile
{
    /// <summary>Whether the system runs this file itself. A script and an AppImage only start a program that lies somewhere else.</summary>
    /// <exception cref="IOException">It cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The system does not allow it.</exception>
    public static bool IsProgram(string path)
    {
        var start = new byte[11];
        using var file = File.OpenRead(path);
        var length = file.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
        var bytes = start.AsSpan(0, length);

        // An AppImage has this in the place that a program leaves empty.
        if (bytes.StartsWith("\u007fELF"u8)) return !bytes[8..].StartsWith("AI"u8);
        return bytes.StartsWith("MZ"u8);
    }
}
