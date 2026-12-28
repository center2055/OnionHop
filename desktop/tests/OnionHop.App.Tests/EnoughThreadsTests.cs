namespace OnionHop.App.Tests;

public sealed class EnoughThreadsTests
{
    /// <summary>See the project file. NoStandstill cannot help there, because no test has begun yet.</summary>
    [Fact]
    public void The_window_never_waits_for_a_thread_that_the_waiting_tests_hold()
    {
        ThreadPool.GetMinThreads(out var threads, out _);

        Assert.InRange(threads, (2 * Environment.ProcessorCount) + 1, int.MaxValue);
    }
}
