using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace OnionHop.Tests;

/// <summary>
/// The one limit for everything that a test waits for. Nothing here takes that long, also on a computer that is busy with
/// something else. It only turns a test that would stand still into a red one, which says what it has waited for.
/// </summary>
internal static class Patience
{
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    public static async Task InTimeAsync(this Task work, [CallerArgumentExpression(nameof(work))] string what = "")
    {
        try
        {
            // Without the cancel of the test. After it the end of a server still takes its moment.
            await work.WaitAsync(Limit, CancellationToken.None);
        }
        catch (TimeoutException) when (!work.IsCompleted)
        {
            throw new TimeoutException($"Waited {Limit.TotalSeconds} seconds in vain for: {what}");
        }
    }

    public static async Task<T> InTimeAsync<T>(this Task<T> work, [CallerArgumentExpression(nameof(work))] string what = "")
    {
        await ((Task)work).InTimeAsync(what);
        return await work;
    }

    /// <summary>Looks again and again until it is so.</summary>
    /// <param name="isSo">What has to become true.</param>
    /// <param name="also">Says more about a failure, such as what has happened instead.</param>
    /// <param name="what">What the test waits for. The compiler puts the question itself here.</param>
    public static async Task UntilAsync(Func<bool> isSo, Func<string>? also = null, [CallerArgumentExpression(nameof(isSo))] string what = "")
    {
        var began = Stopwatch.GetTimestamp();
        while (!isSo())
        {
            if (Stopwatch.GetElapsedTime(began) > Limit) throw new TimeoutException($"Waited {Limit.TotalSeconds} seconds in vain for: {what}\n{also?.Invoke()}");
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
    }
}
