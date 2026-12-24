using System.Security.Cryptography;

namespace OnionHop.Fetch;

/// <summary>Keeps downloaded archives under their checksum, so that no program is downloaded twice.</summary>
public sealed class DownloadCache(string folder, HttpClient client, TimeProvider time)
{
    private const int Rounds = 4;
    private static readonly TimeSpan FirstPause = TimeSpan.FromSeconds(2);

    /// <summary>A server that sends nothing for this long is not going to go on.</summary>
    private static readonly TimeSpan Silence = TimeSpan.FromSeconds(60);

    /// <summary>Path of the archive. Its checksum was compared in this very call.</summary>
    public async Task<string> GetAsync(Download download, CancellationToken cancel)
    {
        var path = Path.Combine(folder, download.Sha256);
        if (File.Exists(path) && await Sha256Async(path, cancel) == download.Sha256) return path;

        Directory.CreateDirectory(folder);
        var newFile = $"{path}.{Guid.NewGuid():N}";
        try
        {
            var address = await DownloadAsync(download, newFile, cancel);
            var actual = await Sha256Async(newFile, cancel);
            if (actual != download.Sha256)
                throw new FetchException($"Wrong checksum: {address} has {actual}, the list says {download.Sha256}.");
            File.Move(newFile, path, overwrite: true);
            return path;
        }
        finally
        {
            File.Delete(newFile);
        }
    }

    private async Task<string> DownloadAsync(Download download, string path, CancellationToken cancel)
    {
        var pause = FirstPause;
        for (var round = 1; ; round++)
        {
            var problems = new List<string>();
            foreach (var address in download.Addresses)
            {
                try
                {
                    await CopyAsync(address, path, cancel);
                    return address;
                }
                catch (Exception e) when (e is HttpRequestException or IOException || e is OperationCanceledException && !cancel.IsCancellationRequested)
                {
                    problems.Add($"{address}: {e.Message}");
                }
            }
            if (round == Rounds) throw new FetchException($"Not downloaded after {Rounds} tries. {string.Join(" ", problems)}");
            await Task.Delay(pause, time, cancel);
            pause *= 2;
        }
    }

    private async Task CopyAsync(string address, string path, CancellationToken cancel)
    {
        using var silence = new CancellationTokenSource(Silence, time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(cancel, silence.Token);
        using var response = await client.GetAsync(new Uri(address), HttpCompletionOption.ResponseHeadersRead, either.Token);
        response.EnsureSuccessStatusCode();

        await using var from = await response.Content.ReadAsStreamAsync(either.Token);
        await using var to = File.Create(path);
        var buffer = new byte[81920];
        int read;
        while ((read = await from.ReadAsync(buffer, either.Token)) > 0)
        {
            silence.CancelAfter(Silence);
            await to.WriteAsync(buffer.AsMemory(0, read), cancel);
        }
    }

    private static async Task<string> Sha256Async(string path, CancellationToken cancel)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancel));
    }
}
