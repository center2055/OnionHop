using System.Diagnostics;
using OnionHop.Platform.Proxy;
using OnionHop.Tests.FakeTorTests;

namespace OnionHop.Tests.Platform;

/// <summary>Programs of the system that are missing, slow or get strange words.</summary>
public sealed class ToolRunnerTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_tool_that_is_not_there_is_no_error() => Assert.Null(await new ToolRunner(TimeProvider.System).RunAsync("onionhop-no-such-tool", [], Cancel));

    [Fact]
    public async Task A_tool_that_hangs_is_ended()
    {
        var time = new FastClock();
        var (tool, arguments) = Slow;
        var others = Running(tool);
        var running = new ToolRunner(time).RunAsync(tool, arguments, Cancel);

        var error = await Assert.ThrowsAsync<IOException>(() => time.RunUntilAsync(running));

        Assert.Equal($"{tool} did not end in time.", error.Message);
        Assert.True(time.Passed >= ToolRunner.TimeLimit);
        await UntilGoneAsync(tool, others);
    }

    [Fact]
    public async Task A_cancel_ends_the_tool()
    {
        using var cancel = new CancellationTokenSource();
        var (tool, arguments) = Slow;
        var others = Running(tool);
        var running = new ToolRunner(TimeProvider.System).RunAsync(tool, arguments, cancel.Token);
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running.WaitAsync(FakeTorLab.Patience, Cancel));
        await UntilGoneAsync(tool, others);
    }

    /// <summary>The names of networks go through here, and everybody can name a network.</summary>
    [Fact]
    public async Task No_word_becomes_a_command()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no program that shows its words, and no tool runs there.");
        const string word = "a b; $(id) `id` \"c\" 'd' \\ > /dev/null";

        var answer = await new ToolRunner(TimeProvider.System).RunAsync("printf", ["%s", word], Cancel);

        Assert.Equal(new ToolAnswer(0, word, ""), answer);
    }

    private static (string Tool, string[] Arguments) Slow => OperatingSystem.IsWindows() ? ("ping", ["-n", "60", "127.0.0.1"]) : ("sleep", ["60"]);

    private static HashSet<int> Running(string tool) => [.. Process.GetProcessesByName(tool).Select(process => process.Id)];

    private static async Task UntilGoneAsync(string tool, HashSet<int> others)
    {
        var patience = Stopwatch.StartNew();
        while (!Running(tool).IsSubsetOf(others))
        {
            Assert.True(patience.Elapsed < FakeTorLab.Patience, $"{tool} still runs.");
            await Task.Delay(10, Cancel);
        }
    }
}
