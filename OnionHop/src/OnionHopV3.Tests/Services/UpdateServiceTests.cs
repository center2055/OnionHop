using OnionHopV3.Core.Services;
using Xunit;

namespace OnionHopV3.Tests.Services;

public sealed class UpdateServiceTests
{
    [Theory]
    [InlineData("v1.0.0", 1, 0, 0)]
    [InlineData("V2.3.4", 2, 3, 4)]
    [InlineData("1.2.3.4", 1, 2, 3, 4)]
    [InlineData("10.20.30", 10, 20, 30)]
    [InlineData("v0.1.0-beta", 0, 1, 0)]
    [InlineData("release-1.2.3", 1, 2, 3)]
    public void ParseVersionFromTag_parses_valid_tags(string tag, int major, int minor, int build, int revision = -1)
    {
        var v = UpdateService.ParseVersionFromTag(tag);
        Assert.Equal(major, v.Major);
        Assert.Equal(minor, v.Minor);
        Assert.Equal(build, v.Build);
        if (revision >= 0)
            Assert.Equal(revision, v.Revision);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("no-numbers")]
    [InlineData("beta")]
    // Releases of the Android app. The desktop app must not offer them as its own update.
    [InlineData("android-beta-1")]
    [InlineData("android-12")]
    public void ParseVersionFromTag_returns_zero_version_for_invalid_or_empty(string? tag)
    {
        var v = UpdateService.ParseVersionFromTag(tag);
        Assert.Equal(0, v.Major);
        Assert.Equal(0, v.Minor);
        Assert.Equal(0, v.Build);
    }

    [Theory]
    [InlineData("v3.12.2", true)]
    [InlineData("v4.0-beta.1", true)]
    [InlineData(null, true)]
    [InlineData("android-2", false)]
    [InlineData("android-beta-1", false)]
    public void IsDesktopRelease_leaves_out_the_android_app(string? tag, bool expected)
        => Assert.Equal(expected, UpdateService.IsDesktopRelease(tag));
}
