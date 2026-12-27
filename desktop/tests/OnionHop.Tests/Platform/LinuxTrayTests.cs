using OnionHop.Platform.Linux;
using OnionHop.Platform.Proxy;

namespace OnionHop.Tests.Platform;

/// <summary>A window that hides where no tray is can never be found again.</summary>
public sealed class LinuxTrayTests
{
    [Theory]
    [InlineData("busctl", 0, "b true\n", true)]
    [InlineData("busctl", 0, "b false\n", false)]
    [InlineData("busctl", 1, "", false)]
    [InlineData("gdbus", 0, "(<true>,)\n", true)]
    [InlineData("gdbus", 0, "(<false>,)\n", false)]
    [InlineData("gdbus", 1, "", false)]
    [InlineData("neither", 0, "true", false)]
    public async Task There_is_a_tray_only_if_the_desktop_says_so(string installed, int exitCode, string output, bool isThere)
    {
        var tray = new LinuxTray(new OneTool(installed, new ToolAnswer(exitCode, output, "")));

        Assert.Equal(isThere, await tray.IsThereAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_desktop_that_does_not_answer_has_none() =>
        Assert.False(await new LinuxTray(new OneTool("busctl", null)).IsThereAsync(TestContext.Current.CancellationToken));

    /// <param name="name">The only one that is installed.</param>
    /// <param name="answer">Null: it never ends.</param>
    private sealed class OneTool(string name, ToolAnswer? answer) : IToolRunner
    {
        public Task<ToolAnswer?> RunAsync(string tool, IReadOnlyList<string> arguments, CancellationToken cancel)
        {
            Assert.Contains("org.kde.StatusNotifierWatcher", arguments);
            if (tool != name) return Task.FromResult<ToolAnswer?>(null);
            return answer is null ? throw new IOException("It did not end in time.") : Task.FromResult<ToolAnswer?>(answer);
        }
    }
}
