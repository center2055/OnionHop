using System.Runtime.InteropServices;
using Avalonia.Input.Platform;

namespace OnionHop.App.Start;

/// <summary>
/// Copies for the pages, and takes it away again after a minute if the user wants that. What somebody has copied themselves
/// meanwhile stays.
/// </summary>
internal sealed class CopiedText : IDisposable
{
    public static readonly TimeSpan Stay = TimeSpan.FromMinutes(1);

    private readonly Func<IClipboard?> _clipboard;
    private readonly Func<bool> _clears;
    private readonly Action<string> _log;
    private readonly ITimer _timer;
    private string? _last;

    /// <param name="clipboard">Of the window. Null: there is none yet.</param>
    /// <param name="clears">Whether the user wants it to be cleared.</param>
    /// <param name="time">For the minute.</param>
    /// <param name="post">Runs something on the thread of the window.</param>
    /// <param name="log">Gets what went wrong, never the text.</param>
    public CopiedText(Func<IClipboard?> clipboard, Func<bool> clears, TimeProvider time, Action<Action> post, Action<string> log)
    {
        (_clipboard, _clears, _log) = (clipboard, clears, log);
        _timer = time.CreateTimer(_ => post(() => _ = ClearNowAsync()), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>False: it is not on the clipboard, so nobody may say so.</summary>
    public Task<bool> CopyAsync(string text) => TryAsync(async clipboard =>
    {
        await clipboard.SetTextAsync(text);
        _last = text;
        _timer.Change(Stay, Timeout.InfiniteTimeSpan);
    });

    /// <summary>After the minute, and when OnionHop ends before it is over.</summary>
    public async Task ClearNowAsync()
    {
        var text = _last;
        _last = null;
        if (text is null || !_clears()) return;
        await TryAsync(async clipboard =>
        {
            if (await clipboard.TryGetTextAsync() == text) await clipboard.ClearAsync();
        });
    }

    public void Dispose() => _timer.Dispose();

    private async Task<bool> TryAsync(Func<IClipboard, Task> work)
    {
        try
        {
            if (_clipboard() is not { } clipboard) return false;
            await work(clipboard);
            return true;
        }
        catch (Exception error) when (error is COMException or TimeoutException)
        {
            _log($"Another program holds the clipboard: {error.Message}");
            return false;
        }
    }
}
