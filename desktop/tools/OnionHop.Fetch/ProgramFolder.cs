using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace OnionHop.Fetch;

/// <summary>Fills or compares a folder with the bundled programs of one system.</summary>
public sealed class ProgramFolder(ProgramList list, DownloadCache cache)
{
    /// <summary>
    /// Puts exactly the listed files into a new folder. If anything goes wrong there is no folder, never half of one.
    /// </summary>
    public async Task FetchAsync(string system, string folder, CancellationToken cancel)
    {
        folder = FullPath(folder);
        if (File.Exists(folder) || Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
            throw new FetchException($"{folder} is not empty. Delete it first, or compare it with 'check'.");

        // All archives are compared with their checksums before the first one is unpacked.
        var archives = await GetArchivesAsync(system, cancel);

        var unfinished = $"{folder}.{Guid.NewGuid():N}";
        try
        {
            Directory.CreateDirectory(unfinished);
            foreach (var (download, archive) in archives)
            {
                ArchiveReader.Read(archive, download, (file, content) => Write(PathIn(unfinished, file.To), content));
            }
            foreach (var file in list.DownloadsFor(system).SelectMany(d => d.Files)) CompareWithList(PathIn(unfinished, file.To), file);
            if (!OperatingSystem.IsWindows()) SetModes(unfinished, list.DownloadsFor(system));
            if (Directory.Exists(folder)) Directory.Delete(folder);
            Directory.Move(unfinished, folder);
        }
        finally
        {
            if (Directory.Exists(unfinished)) Directory.Delete(unfinished, recursive: true);
        }
    }

    /// <summary>
    /// Everything in which a folder differs from the list. It takes the system, because a program for the wrong
    /// processor is a difference too (#89, #95).
    /// </summary>
    public async Task<IReadOnlyList<string>> CheckAsync(string system, string folder, CancellationToken cancel)
    {
        var problems = new List<string>();
        var known = new HashSet<string>(StringComparer.Ordinal);

        void Compare(ArchivedFile file, Stream content)
        {
            known.Add(file.To);
            var path = PathIn(folder, file.To);
            if (!File.Exists(path)) problems.Add($"missing: {file.To}");
            else if (!HasContent(path, content)) problems.Add($"different: {file.To}");
            else if (!OperatingSystem.IsWindows() && file.Executable && !File.GetUnixFileMode(path).HasFlag(UnixFileMode.UserExecute))
                problems.Add($"not executable: {file.To}");
        }

        foreach (var (download, archive) in await GetArchivesAsync(system, cancel)) ArchiveReader.Read(archive, download, Compare);

        // Built programs come out a little different on every computer, so their content cannot be compared.
        foreach (var file in list.BuildsFor(system).SelectMany(b => b.Target.Files))
        {
            known.Add(file);
            var path = PathIn(folder, file);
            if (!File.Exists(path)) problems.Add($"not built: {file}");
            else if (await NeedsVisualCAsync(path, cancel)) problems.Add($"needs the Visual C++ runtime: {file}");
        }

        var present = Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories) : [];
        problems.AddRange(present.Select(path => Path.GetRelativePath(folder, path).Replace('\\', '/')).Where(name => !known.Contains(name))
            .Order(StringComparer.Ordinal).Select(name => $"not in the list: {name}"));
        return problems;
    }

    private async Task<IReadOnlyList<(Download Download, string Archive)>> GetArchivesAsync(string system, CancellationToken cancel)
    {
        var archives = new List<(Download, string)>();
        foreach (var download in list.DownloadsFor(system)) archives.Add((download, await cache.GetAsync(download, cancel)));
        return archives;
    }

    private static string PathIn(string folder, string name)
    {
        var root = FullPath(folder) + Path.DirectorySeparatorChar;
        var path = Path.GetFullPath(Path.Combine(root, name));
        return path.StartsWith(root, StringComparison.Ordinal)
            ? path
            : throw new FetchException($"The list has a target outside of the folder: {name}");
    }

    private static string FullPath(string folder) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

    private static void Write(string path, Stream content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var file = new FileStream(path, FileMode.CreateNew);
        content.CopyTo(file);
    }

    /// <summary>A wrong value in the list would only show when somebody starts the tunnel.</summary>
    private static void CompareWithList(string path, ArchivedFile file)
    {
        if (file.Sha256 is null) return;
        using var content = File.OpenRead(path);
        var actual = Convert.ToHexStringLower(SHA256.HashData(content));
        if (actual != file.Sha256) throw new FetchException($"Wrong checksum: {file.To} has {actual}, the list says {file.Sha256}.");
    }

    private static bool HasContent(string path, Stream content)
    {
        using var file = File.OpenRead(path);
        return SHA256.HashData(file).AsSpan().SequenceEqual(SHA256.HashData(content));
    }

    /// <summary>
    /// Windows does not have this library. ArtiHop once needed it and did not start on a new computer (fixed in 3.8.6).
    /// The name stands in the program as plain text.
    /// </summary>
    private static async Task<bool> NeedsVisualCAsync(string path, CancellationToken cancel) =>
        path.EndsWith(".exe", StringComparison.Ordinal) && (await File.ReadAllBytesAsync(path, cancel)).AsSpan().IndexOf("VCRUNTIME"u8) >= 0;

    /// <summary>In Tor's archives only the owner may read the files, but an installed program is used by everybody.</summary>
    [UnsupportedOSPlatform("windows")]
    private static void SetModes(string folder, IEnumerable<Download> downloads)
    {
        const UnixFileMode Read = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
        const UnixFileMode Run = Read | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;

        foreach (var file in downloads.SelectMany(d => d.Files)) File.SetUnixFileMode(PathIn(folder, file.To), file.Executable ? Run : Read);
        foreach (var inner in Directory.EnumerateDirectories(folder, "*", SearchOption.AllDirectories).Append(folder)) File.SetUnixFileMode(inner, Run);
    }
}
