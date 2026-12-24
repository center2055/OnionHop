using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Time.Testing;
using OnionHop.Fetch;

namespace OnionHop.Tests.Fetch;

/// <summary>A web server, a cache and an empty folder for one test.</summary>
public sealed class FetchLab : IAsyncDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("onionhop-fetch-test-");
    private readonly HttpClient client = new();
    private readonly FakeTimeProvider time = new();

    public FetchLab() => Cache = new DownloadCache(CacheFolder, client, time);

    public FileServer Server { get; } = new();

    public DownloadCache Cache { get; }

    public string CacheFolder => Path.Combine(root.FullName, "cache");

    public string Folder => Path.Combine(root.FullName, "parent", "programs");

    public string[] CachedFiles => Directory.Exists(CacheFolder) ? Directory.GetFiles(CacheFolder) : [];

    /// <summary>Everything beside and in the folder, to see that nothing was left behind.</summary>
    public string[] Written => Directory.Exists(Path.Combine(root.FullName, "parent"))
        ? Directory.GetFileSystemEntries(Path.Combine(root.FullName, "parent"), "*", SearchOption.AllDirectories)
        : [];

    public Download Offer(string name, byte[] content, params ArchivedFile[] files) =>
        new("test", [Server.Add(name, content)], Sha256(content), ["app"], files);

    /// <summary>Lets the time of the program run a hundred times faster, so that no test waits for a pause.</summary>
    public async Task<T> RunAsync<T>(Task<T> work)
    {
        // Five real seconds are more than eight minutes in here. Who is not done by then waits forever.
        for (var i = 0; i < 250 && !work.IsCompleted; i++)
        {
            time.Advance(TimeSpan.FromSeconds(2));
            await Task.WhenAny(work, Task.Delay(20));
        }
        return await work.WaitAsync(TimeSpan.FromSeconds(10));
    }

    public Task<string> DownloadAsync(Download download) => RunAsync(Cache.GetAsync(download, TestContext.Current.CancellationToken));

    public Task FetchAsync(params Download[] downloads) => RunAsync(FetchAllAsync(downloads));

    public Task<IReadOnlyList<string>> CheckAsync(IReadOnlyList<Download> downloads, params Build[] builds) =>
        RunAsync(new ProgramFolder(new ProgramList([], downloads, builds), Cache).CheckAsync("test", Folder, TestContext.Current.CancellationToken));

    public static string Sha256(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

    public static byte[] TarGz(params (string Name, string Text)[] files) =>
        TarGz([.. files.Select(f => new PaxTarEntry(TarEntryType.RegularFile, f.Name) { DataStream = new MemoryStream(Encoding.UTF8.GetBytes(f.Text)) })]);

    public static byte[] TarGz(params TarEntry[] entries)
    {
        var result = new MemoryStream();
        using (var tar = new TarWriter(new GZipStream(result, CompressionLevel.Fastest)))
        {
            foreach (var entry in entries) tar.WriteEntry(entry);
        }
        return result.ToArray();
    }

    public static byte[] Zip(params (string Name, string Text)[] files)
    {
        var result = new MemoryStream();
        using (var zip = new ZipArchive(result, ZipArchiveMode.Create))
        {
            foreach (var (name, text) in files)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(text);
            }
        }
        return result.ToArray();
    }

    public async ValueTask DisposeAsync()
    {
        await Server.DisposeAsync();
        client.Dispose();
        root.Delete(recursive: true);
    }

    private async Task<bool> FetchAllAsync(Download[] downloads)
    {
        await new ProgramFolder(new ProgramList([], downloads, []), Cache).FetchAsync("test", Folder, TestContext.Current.CancellationToken);
        return true;
    }
}
