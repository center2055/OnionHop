using Microsoft.Extensions.Time.Testing;
using OnionHop.Fetch;

namespace OnionHop.Tests.Fetch;

public sealed class DownloadCacheTests
{
    private static readonly byte[] Content = [.. Enumerable.Range(0, 300_000).Select(i => (byte)(i * 7))];

    [Fact]
    public async Task The_same_archive_is_downloaded_only_once()
    {
        await using var lab = new FetchLab();
        var download = lab.Offer("a.zip", Content);

        await lab.DownloadAsync(download);
        var path = await lab.DownloadAsync(download);

        Assert.Equal(Content, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
        Assert.Equal(["a.zip"], lab.Server.Requests);
    }

    [Theory]
    [InlineData(Fault.HangsUp)]
    [InlineData(Fault.FallsSilent)]
    public async Task A_broken_download_is_tried_again(Fault fault)
    {
        await using var lab = new FetchLab();
        lab.Server.Plan(fault, fault);

        var path = await lab.DownloadAsync(lab.Offer("a.zip", Content));

        Assert.Equal(Content, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
        Assert.InRange(lab.Server.Requests.Count, 3, 4);
    }

    /// <summary>33 MB over a slow line take much longer than the longest silence.</summary>
    [Fact]
    public async Task A_slow_download_that_goes_on_is_not_given_up()
    {
        await using var lab = new FetchLab();
        var time = new FakeTimeProvider();
        using var client = new HttpClient(new SlowServer(time));
        var cache = new DownloadCache(lab.CacheFolder, client, time);

        var path = await cache.GetAsync(lab.Offer("a.zip", Content), TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Equal(Content, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_stopped_download_ends_at_once_and_leaves_nothing_behind()
    {
        await using var lab = new FetchLab();
        lab.Server.Plan(Fault.FallsSilent);
        using var stop = new CancellationTokenSource();
        var download = lab.Cache.GetAsync(lab.Offer("a.zip", Content), stop.Token);
        while (lab.CachedFiles.Length == 0) await Task.Delay(10, TestContext.Current.CancellationToken);

        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => download.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.Empty(lab.CachedFiles);
        Assert.Single(lab.Server.Requests);
    }

    [Fact]
    public async Task A_server_that_never_sends_everything_is_given_up()
    {
        await using var lab = new FetchLab();
        lab.Server.Plan([.. Enumerable.Repeat(Fault.HangsUp, 20)]);

        var error = await Assert.ThrowsAsync<FetchException>(() => lab.DownloadAsync(lab.Offer("a.zip", Content)));

        Assert.Contains("Not downloaded after 4 tries", error.Message, StringComparison.Ordinal);
        Assert.Empty(lab.CachedFiles);
    }

    /// <summary>Tor moves old versions from its main server to its archive. 3.13 stored the error page instead.</summary>
    [Fact]
    public async Task The_second_address_is_used_when_the_first_has_lost_the_file()
    {
        await using var lab = new FetchLab();
        var download = lab.Offer("archive.zip", Content);

        await lab.DownloadAsync(download with { Addresses = [lab.Server.AddressOf("gone.zip"), .. download.Addresses] });

        Assert.Equal(["gone.zip", "archive.zip"], lab.Server.Requests);
    }

    [Fact]
    public async Task An_archive_with_a_wrong_checksum_is_not_kept()
    {
        await using var lab = new FetchLab();
        var download = lab.Offer("a.zip", Content);
        lab.Server.Add("a.zip", [.. Content, 1]);

        var error = await Assert.ThrowsAsync<FetchException>(() => lab.DownloadAsync(download));

        Assert.StartsWith("Wrong checksum", error.Message, StringComparison.Ordinal);
        Assert.Empty(lab.CachedFiles);
    }

    [Fact]
    public async Task A_file_that_changed_in_the_cache_is_downloaded_again()
    {
        await using var lab = new FetchLab();
        var download = lab.Offer("a.zip", Content);
        await File.WriteAllTextAsync(await lab.DownloadAsync(download), "changed", TestContext.Current.CancellationToken);

        var path = await lab.DownloadAsync(download);

        Assert.Equal(Content, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
    }

    private sealed class SlowServer(FakeTimeProvider time) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage { Content = new StreamContent(new SlowStream(time)) });
    }

    /// <summary>Six pieces, and 40 seconds pass before each one.</summary>
    private sealed class SlowStream(FakeTimeProvider time) : MemoryStream(Content)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            time.Advance(TimeSpan.FromSeconds(40));
            cancellationToken.ThrowIfCancellationRequested();
            return base.ReadAsync(buffer[..Math.Min(buffer.Length, 50_000)], cancellationToken);
        }
    }
}
