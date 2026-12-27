using System.Globalization;
using OnionHop.Core;
using OnionHop.Core.Settings;

namespace OnionHop.App.Updates;

/// <summary>
/// Finds out whether there is a newer OnionHop. By itself it asks at most once a day and only through a Tor that is
/// connected. It downloads and installs nothing, and says nothing if there is no answer.
/// </summary>
/// <param name="web">Opens the way to the internet, through Tor at this port.</param>
/// <param name="folder">The settings folder, for the last answer.</param>
/// <param name="own">The version that runs, as in a tag.</param>
/// <param name="time">For the pauses.</param>
/// <param name="log">Gets what went wrong.</param>
internal sealed class UpdateNotice(Func<int?, HttpMessageHandler> web, string folder, string own, TimeProvider time, Action<string> log)
{
    public static readonly TimeSpan Between = TimeSpan.FromDays(1);

    /// <summary>The first websites that the user opens go first.</summary>
    public static readonly TimeSpan HeadStart = TimeSpan.FromSeconds(30);

    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly string _path = Path.Combine(folder, Contracts.SettingsFiles.NewestVersion);

    /// <summary>What the last answer said, if that is newer than this version. After an update it no longer is.</summary>
    public string? Known(UpdateChannel channel) => Read() is { } last ? AppVersion.Newer(own, last.Tags, channel) : null;

    /// <summary>Asks as long as the connection stands, which can be weeks. Never fails.</summary>
    /// <param name="torPort">Of the connection.</param>
    /// <param name="channel">Read again before each question.</param>
    /// <param name="tell">Runs after each answer.</param>
    /// <param name="cancel">The connection is gone, or the user does not want it any more.</param>
    public async Task KeepAskingAsync(int torPort, Func<UpdateChannel> channel, Action tell, CancellationToken cancel)
    {
        try
        {
            while (true)
            {
                var rest = Read() is { } last ? last.At + Between - time.GetUtcNow() : TimeSpan.Zero;
                await Task.Delay(rest > Between ? HeadStart : rest > HeadStart ? rest : HeadStart, time, cancel);
                await AskAsync(torPort, channel(), cancel);
                tell();
            }
        }
        catch (OperationCanceledException)
        {
            // Asked again with the next connection.
        }
    }

    /// <summary>One question, for a click too. False: no answer.</summary>
    public async Task<bool> AskAsync(int torPort, UpdateChannel channel, CancellationToken cancel)
    {
        using var limit = new CancellationTokenSource(Patience, time);
        using var both = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, cancel);
        try
        {
            Write(await ReleaseList.ReadAsync(web(torPort), channel, both.Token));
            return true;
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException && !cancel.IsCancellationRequested)
        {
            // This counts as asked as well, or it would be tried again with every connection.
            log($"The question for a new version got no answer: {error.Message}");
            Write(Read()?.Tags ?? []);
            return false;
        }
    }

    private (DateTimeOffset At, string[] Tags)? Read()
    {
        try
        {
            var lines = File.ReadAllLines(_path);
            return lines.Length > 0 && DateTimeOffset.TryParse(lines[0], CultureInfo.InvariantCulture, out var at) ? (at, lines[1..]) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Only the newest tags matter, but which ones those are depends on what the user wants to hear of.</summary>
    private void Write(IEnumerable<string> tags)
    {
        string[] newest = [.. new[] { UpdateChannel.Stable, UpdateChannel.Preview }.Select(channel => AppVersion.Newer(own, tags, channel)).OfType<string>().Distinct()];
        try
        {
            File.WriteAllLines(_path, [time.GetUtcNow().ToString("O", CultureInfo.InvariantCulture), .. newest]);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            log($"The answer about new versions could not be saved: {error.Message}");
        }
    }
}
