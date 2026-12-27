using System.Runtime.CompilerServices;
using Microsoft.Extensions.Time.Testing;

namespace OnionHop.Tests.FakeTorTests;

/// <summary>A clock that only runs when a test says so.</summary>
public sealed class FastClock : FakeTimeProvider
{
    private readonly DateTimeOffset _start;

    public FastClock() : base(new DateTimeOffset(2026, 12, 24, 18, 0, 0, TimeSpan.Zero)) => _start = GetUtcNow();

    public TimeSpan Passed => GetUtcNow() - _start;

    /// <summary>Lets time pass in steps until the task is done.</summary>
    public async Task RunUntilAsync(Task done, int secondsPerStep = 5, [CallerArgumentExpression(nameof(done))] string what = "")
    {
        var limit = Task.Delay(Patience.Limit);
        while (!done.IsCompleted && !limit.IsCompleted)
        {
            Advance(TimeSpan.FromSeconds(secondsPerStep));
            // The work that waited for this moment gets a moment of real time. On Windows even the shortest is this long.
            await Task.WhenAny(done, Task.Delay(15));
        }

        if (!done.IsCompleted) throw new TimeoutException($"In vain, although {Passed.TotalSeconds} seconds have passed for it: {what}");
        await done;
    }

    public async Task<T> RunUntilAsync<T>(Task<T> done, int secondsPerStep = 5, [CallerArgumentExpression(nameof(done))] string what = "")
    {
        await RunUntilAsync((Task)done, secondsPerStep, what);
        return await done;
    }
}
