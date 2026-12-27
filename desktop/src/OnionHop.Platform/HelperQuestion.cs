using System.Security.Cryptography;

namespace OnionHop.Platform;

/// <summary>
/// The question for administrator rights. No system lets a program take it back, so it stays on the screen when the user has
/// called it off in OnionHop. Whoever asks again waits for the answer to the same one, else there would be two.
/// </summary>
/// <param name="starter">Asks the user. One caller at a time.</param>
internal sealed class HelperQuestion(IHelperStarter starter) : IAsyncDisposable
{
    private const int CodeLength = 32;

    private readonly CancellationTokenSource _over = new();

    /// <summary>Nobody waits for its answer.</summary>
    private Asked? _calledOff;

    private Task _closing = Task.CompletedTask;

    /// <param name="Code">For the start line of the helper. New for each question.</param>
    /// <param name="Helper">Leads to whoever has connected.</param>
    private sealed record Asked(string Code, Task<Stream> Helper);

    /// <exception cref="Core.Connecting.ReasonException">The user said no, or no helper came.</exception>
    public async Task<(string Code, Stream Helper)> AskAsync(CancellationToken cancel)
    {
        var asked = Interlocked.Exchange(ref _calledOff, null) is { Helper.IsFaulted: false } open ? open : Ask();
        try
        {
            return (asked.Code, await asked.Helper.WaitAsync(cancel).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            _calledOff = asked;
            _closing = CloseUnlessTakenAsync(asked);
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _over.CancelAsync().ConfigureAwait(false);
        await _closing.ConfigureAwait(false);
    }

    private Asked Ask()
    {
        var code = RandomNumberGenerator.GetHexString(CodeLength);
        return new Asked(code, starter.StartAsync(code, _over.Token));
    }

    /// <summary>A helper that is allowed when nobody wants it any more ends as soon as its pipe is closed.</summary>
    private async Task CloseUnlessTakenAsync(Asked asked)
    {
        await ((Task)asked.Helper).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (Interlocked.CompareExchange(ref _calledOff, null, asked) != asked || !asked.Helper.IsCompletedSuccessfully) return;
        await (await asked.Helper.ConfigureAwait(false)).DisposeAsync().ConfigureAwait(false);
    }
}
