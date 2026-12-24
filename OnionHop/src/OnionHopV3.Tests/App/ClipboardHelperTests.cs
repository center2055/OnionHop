using OnionHopV3.App.Services;
using Xunit;

namespace OnionHopV3.Tests.App;

/// <summary>
/// On Linux the copy buttons used wl-copy whenever it was installed, also in an X11 session where it cannot work, and
/// otherwise xclip, also when it was not installed. Neither failure was noticed, so nothing was copied.
/// </summary>
public sealed class ClipboardHelperTests
{
    [Theory]
    [InlineData(null, new[] { "xclip" })]
    [InlineData("", new[] { "xclip" })]
    [InlineData("wayland-0", new[] { "wl-copy", "xclip" })]
    public void The_session_decides_which_tools_are_tried(string? waylandDisplay, string[] expected) =>
        Assert.Equal(expected, ClipboardHelper.LinuxCopyTools(waylandDisplay));

    [Theory]
    [InlineData("wl-copy", "wl-paste", "--no-newline")]
    [InlineData("xclip", "xclip", "-selection clipboard -o")]
    public void Clearing_reads_back_exactly_what_was_copied(string copyTool, string tool, string arguments) =>
        Assert.Equal((tool, arguments), ClipboardHelper.LinuxPasteCommand(copyTool));

    [Fact]
    public async Task A_tool_that_is_missing_or_fails_does_not_count_as_copied()
    {
        Assert.False(await ClipboardHelper.TryCopyWithAsync("onionhop-no-such-tool", "text"));
        // Stand-ins that every system has: one that ends with an error, one that reads its input to the end.
        Assert.False(await ClipboardHelper.TryCopyWithAsync(OperatingSystem.IsWindows() ? "where" : "false", "text"));
        Assert.True(await ClipboardHelper.TryCopyWithAsync("sort", "text"));
    }
}
