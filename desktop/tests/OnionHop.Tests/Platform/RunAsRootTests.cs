using OnionHop.Platform.Linux;

namespace OnionHop.Tests.Platform;

/// <summary>The rest needs a real root and is in ci/tunnel-linux.sh.</summary>
public sealed class RunAsRootTests
{
    /// <summary>A new user has no ~/.config yet. If root makes it, no other program of this user can write there.</summary>
    [Theory]
    [InlineData("/home/jane/.config/OnionHop", "/home/jane", ".config")]
    [InlineData("/home/jane/.local/share/OnionHop", "/home/jane", "share,.local")]
    [InlineData("/etc/OnionHop", "/home/jane", "")]
    public void The_folders_above_belong_to_the_user_again_too_issue_89(string folder, string home, string expected)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows writes paths in another way.");
        Assert.Equal(expected, string.Join(',', RunAsRoot.Above(folder, home).Select(Path.GetFileName)));
    }
}
