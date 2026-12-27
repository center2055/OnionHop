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

    /// <summary>Kept here too: where it cannot be saved, the next question would come at once.</summary>
    private volatile Answer? _last;

    /// <summary>For a user who has chosen nothing.</summary>
    public UpdateChannel UsualChannel { get; } = AppVersion.ChannelOf(own);

    /// <param name="At">When it was asked, also if nobody has answered.</param>
    /// <param name="Channel">Which versions it was about. An answer about unfinished ones names the finished ones too.</param>
    /// <param name="Tags">The newest versions.</param>
    private sealed record Answer(DateTimeOffset At, UpdateChannel Channel, IReadOnlyList<string> Tags);

    /// <summary>What the last answer said, if that is newer than this version. After an update it no longer is.</summary>
    public string? Known(UpdateChannel channel) => Last() is { } last ? AppVersion.Newer(own, last.Tags, channel) : null;

    /// <summary>Asks as long as the connection stands, which can be weeks. Never fails.</summary>
    /// <param name="torPort">Of the connection.</param>
    /// <param name="channel">Which versions the user wants to hear of.</param>
    /// <param name="tell">Runs after each answer.</param>
    /// <param name="cancel">The connection is gone, or the user does not want it any more.</param>
    public async Task KeepAskingAsync(int torPort, UpdateChannel channel, Action tell, CancellationToken cancel)
    {
        try
        {
            while (true)
            {
                await Task.Delay(Rest(channel), time, cancel);
                await AskAsync(torPort, channel, cancel);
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
            Keep(channel, await ReleaseList.ReadAsync(web(torPort), channel, both.Token));
            return true;
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException)
        {
            cancel.ThrowIfCancellationRequested();

            // This counts as asked as well, or it would be tried again with every connection.
            log($"The question for a new version got no answer: {error.Message}");
            Keep(channel, Last()?.Tags ?? []);
            return false;
        }
    }

    /// <summary>Until the next question. Whoever has just chosen previews does not wait until tomorrow.</summary>
    private TimeSpan Rest(UpdateChannel channel)
    {
        if (Last() is not { } last || (channel == UpdateChannel.Preview && last.Channel != channel)) return HeadStart;
        var rest = last.At + Between - time.GetUtcNow();
        return rest > Between || rest < HeadStart ? HeadStart : rest;
    }

    private Answer? Last()
    {
        if (_last is { } last) return last;
        try
        {
            var lines = File.ReadAllLines(_path);
            return lines.Length > 1 && DateTimeOffset.TryParse(lines[0], CultureInfo.InvariantCulture, out var at) && Enum.TryParse<UpdateChannel>(lines[1], out var channel)
                ? new Answer(at, channel, lines[2..])
                : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Only the newest tags matter, but which ones those are depends on what the user wants to hear of.</summary>
    private void Keep(UpdateChannel asked, IReadOnlyList<string> tags)
    {
        string[] newest = [.. new[] { UpdateChannel.Stable, UpdateChannel.Preview }.Select(channel => AppVersion.Newer(own, tags, channel)).OfType<string>().Distinct()];
        _last = new Answer(time.GetUtcNow(), asked, newest);
        try
        {
            File.WriteAllLines(_path, [_last.At.ToString("O", CultureInfo.InvariantCulture), $"{asked}", .. newest]);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            log($"The answer about new versions could not be saved: {error.Message}");
        }
    }
}
