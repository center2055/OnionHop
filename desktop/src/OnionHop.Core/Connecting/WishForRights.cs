using OnionHop.Core.Covering;

namespace OnionHop.Core.Connecting;

/// <summary>
/// A wish that needs admin rights while a connection stands or comes back. The system asks the user beside everything else,
/// because he can walk away from the question and Tor can end meanwhile. Until he says yes, all goes on as before.
/// </summary>
internal sealed class WishForRights(RunContext run) : IAsyncDisposable
{
    private RunEvent.Change? _wish;
    private Task<Reason?>? _question;
    private CancellationTokenSource _stop = new();

    /// <summary>Passes the news on. A wish that has to wait for the user comes back when he has said yes.</summary>
    /// <returns>Null: there is nothing to do.</returns>
    public async Task<RunEvent?> SiftAsync(RunEvent news)
    {
        switch (news)
        {
            case RunEvent.Change wish:
                if (_wish is { } older) run.Answer(older.Answer, new Reason(ReasonCode.Canceled, "A newer wish has taken its place"));
                _wish = null;

                // Nobody should say yes to something that then does not come.
                if (Cover.WhyNot(wish.Request, run.Parts.Tunnel) is { } missing)
                {
                    await CloseAsync().ConfigureAwait(false);
                    run.Answer(wish.Answer, missing);
                    return null;
                }

                if (!run.Cover.NeedsPermission(wish.Request))
                {
                    await CloseAsync().ConfigureAwait(false);
                    return wish;
                }

                _wish = wish;
                if (_question is null) Open();
                return null;

            // An answer to a question that was closed can still come, and then another one may be open.
            case RunEvent.RightsAnswered when _wish is null || _question is not { IsCompleted: true }:
                return null;

            case RunEvent.RightsAnswered:
                var (waiting, refusal) = (_wish, await _question.ConfigureAwait(false));
                _wish = null;
                await CloseAsync().ConfigureAwait(false);
                if (refusal is null) return waiting;
                run.Answer(waiting.Answer, refusal);
                return null;

            default:
                return news;
        }
    }

    /// <summary>Whoever still waits is answered by <see cref="ConnectionService"/>.</summary>
    public async ValueTask DisposeAsync()
    {
        await CloseAsync().ConfigureAwait(false);
        _stop.Dispose();
    }

    private void Open()
    {
        _question = AskAsync(_stop.Token);
        _question.ContinueWith(_ => run.Post(new RunEvent.RightsAnswered()), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    private async Task<Reason?> AskAsync(CancellationToken cancel)
    {
        try
        {
            return await run.Cover.AskPermissionAsync(cancel).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            return Step.ReasonFor(error, ReasonCode.AdminDeclined);
        }
    }

    private async Task CloseAsync()
    {
        if (_question is null) return;
        await _stop.CancelAsync().ConfigureAwait(false);
        await _question.ConfigureAwait(false);
        _stop.Dispose();
        (_question, _stop) = (null, new CancellationTokenSource());
    }
}
