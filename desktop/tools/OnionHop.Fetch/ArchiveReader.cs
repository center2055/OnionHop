using System.Formats.Tar;
using System.IO.Compression;

namespace OnionHop.Fetch;

/// <summary>
/// Hands out the listed files of an archive. Nothing else in it is ever written, so a name such as "../x" in an
/// archive has no effect.
/// </summary>
public static class ArchiveReader
{
    public static void Read(string archive, Download download, Action<ArchivedFile, Stream> use)
    {
        var missing = download.Files.ToDictionary(f => f.From);
        try
        {
            foreach (var (name, open) in download.Addresses[0].EndsWith(".zip", StringComparison.Ordinal) ? Zip(archive) : TarGz(archive))
            {
                if (!missing.Remove(name, out var file)) continue;
                use(file, open() ?? throw new FetchException($"'{name}' is no plain file in {download.Addresses[0]}."));
            }
        }
        catch (InvalidDataException e)
        {
            throw new FetchException($"{download.Addresses[0]} is damaged: {e.Message}");
        }
        if (missing.Count > 0)
            throw new FetchException($"{download.Addresses[0]} does not have {string.Join(", ", missing.Keys)}.");
    }

    private static IEnumerable<(string Name, Func<Stream?> Open)> Zip(string archive)
    {
        using var zip = ZipFile.OpenRead(archive);
        foreach (var entry in zip.Entries)
        {
            yield return (Normal(entry.FullName), entry.Open);
        }
    }

    private static IEnumerable<(string Name, Func<Stream?> Open)> TarGz(string archive)
    {
        using var packed = new GZipStream(File.OpenRead(archive), CompressionMode.Decompress);
        using var tar = new TarReader(packed);
        while (tar.GetNextEntry() is { } entry)
        {
            // A link would bring in a file that is not in the list.
            var isFile = entry.EntryType is TarEntryType.RegularFile or TarEntryType.V7RegularFile;
            yield return (Normal(entry.Name), () => isFile ? entry.DataStream ?? Stream.Null : null);
        }
    }

    /// <summary>Some zip programs write backslashes, some tar programs a leading "./".</summary>
    private static string Normal(string name)
    {
        var slashes = name.Replace('\\', '/');
        return slashes.StartsWith("./", StringComparison.Ordinal) ? slashes[2..] : slashes;
    }
}
