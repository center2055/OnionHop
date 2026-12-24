using OnionHopV3.Core.Models;
using Xunit;

namespace OnionHopV3.Tests.Models;

/// <summary>What GitHub answers ends up in a notice and in a link, so only a desktop version may get through.</summary>
public sealed class ReleaseTagTests
{
    [Theory]
    [InlineData("v3.14")]
    [InlineData("v3.12.2")]
    [InlineData("v1.2.3.4")]
    [InlineData("v4.0-beta.1")]
    [InlineData("v4.0-rc")]
    public void Desktop_versions_are_read(string tag)
    {
        var release = ReleaseTag.TryParse(tag);

        Assert.NotNull(release);
        Assert.Equal(tag[1..], release.Number);
        Assert.Equal("https://github.com/center2055/OnionHop/releases/tag/" + tag, release.PageUrl);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("3.14")]
    [InlineData("v3")]
    [InlineData("v3.14.")]
    [InlineData(" v3.14")]
    [InlineData("v3.14\n")]
    [InlineData("v12345.0")]
    [InlineData("v3.14-macfix1")]
    [InlineData("v3.12^{}")]
    [InlineData("v3.14/../../../../other")]
    [InlineData("v3.14?x=1")]
    [InlineData("v\u0663.\u0661")]
    [InlineData("android-4")]
    [InlineData("android-beta-1")]
    public void Anything_else_is_not(string? tag) => Assert.Null(ReleaseTag.TryParse(tag));

    [Fact]
    public void Versions_are_compared_as_numbers_and_a_finished_one_beats_its_previews()
    {
        string[] ascending = ["v3.9", "v3.10", "v3.12.2", "v4.0-alpha.1", "v4.0-beta.2", "v4.0-beta.10", "v4.0-rc.1", "v4.0", "v4.0.1"];
        for (var i = 1; i < ascending.Length; i++)
        {
            var lower = ReleaseTag.TryParse(ascending[i - 1])!;
            var higher = ReleaseTag.TryParse(ascending[i])!;
            Assert.True(lower.CompareTo(higher) < 0, $"{lower.Tag} should be below {higher.Tag}");
            Assert.True(higher.CompareTo(lower) > 0, $"{higher.Tag} should be above {lower.Tag}");
        }

        Assert.Equal(0, ReleaseTag.TryParse("v3.14")!.CompareTo(ReleaseTag.TryParse("v3.14.0")));
    }

    [Theory]
    [InlineData("https://github.com/center2055/OnionHop/releases/tag/v3.14", "v3.14")]
    [InlineData("http://github.com/center2055/OnionHop/releases/tag/v3.14", null)]
    [InlineData("https://github.com.example.com/center2055/OnionHop/releases/tag/v3.14", null)]
    [InlineData("https://github.com@example.com/center2055/OnionHop/releases/tag/v3.14", null)]
    [InlineData("https://github.com/someone/OnionHop/releases/tag/v3.14", null)]
    [InlineData("https://github.com/center2055/OnionHop/releases/tag/android-5", null)]
    [InlineData("https://github.com/center2055/OnionHop/releases", null)]
    [InlineData("/center2055/OnionHop/releases/tag/v3.14", null)]
    [InlineData(null, null)]
    public void Only_the_page_of_a_desktop_release_counts(string? url, string? expected) =>
        Assert.Equal(expected, ReleaseTag.FromPageUrl(url)?.Tag);
}
