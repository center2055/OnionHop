using System.Net;
using OnionHopV3.Core.Models;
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

    [Theory]
    [InlineData("https://github.com/center2055/OnionHop/releases/tag/v3.14", "v3.14")]
    [InlineData("https://github.com/center2055/OnionHop/releases/tag/android-5", null)]
    [InlineData("https://example.com/v3.14", null)]
    [InlineData(null, null)]
    public async Task Stable_reads_the_version_from_the_redirect(string? location, string? expected)
    {
        var asked = new List<string>();
        using var client = ClientAnswering(asked, () =>
        {
            var response = new HttpResponseMessage(location == null ? HttpStatusCode.OK : HttpStatusCode.Found);
            response.Headers.Location = location == null ? null : new Uri(location);
            return response;
        });

        var newest = await UpdateService.FindNewestAsync(client, includePreviews: false);

        Assert.Equal(expected, newest?.Tag);
        Assert.Equal("https://github.com/center2055/OnionHop/releases/latest", Assert.Single(asked));
    }

    [Fact]
    public async Task Preview_takes_the_highest_version_of_all_tags()
    {
        string[] tags = ["android-99", "v3.9", "v4.0-beta.2", "v4.0-beta.10", "v3.12.2", "v3.8^{}", "v99.0-macfix1"];
        var refs = string.Concat(tags.Select(tag => $"003f{new string('a', 40)} refs/tags/{tag}\n"));
        var asked = new List<string>();
        using var client = ClientAnswering(asked, () => new HttpResponseMessage { Content = new StringContent(refs) });

        var newest = await UpdateService.FindNewestAsync(client, includePreviews: true);

        Assert.Equal("v4.0-beta.10", newest?.Tag);
        Assert.Single(asked);
    }

    [Fact]
    public void Newest_leaves_out_previews_unless_wanted()
    {
        string?[] tags = ["v3.13", null, "android-5", "v4.0-beta.1", "v3.9"];

        Assert.Equal("v3.13", UpdateService.Newest(tags, includePreviews: false)?.Tag);
        Assert.Equal("v4.0-beta.1", UpdateService.Newest(tags, includePreviews: true)?.Tag);
        Assert.Null(UpdateService.Newest([], includePreviews: true));
    }

    [Theory]
    [InlineData("v3.14", "v3.13", false, true)]
    [InlineData("v3.13", "v3.13", false, false)]
    [InlineData("v3.13.0", "v3.13", false, false)]
    [InlineData("v3.12.2", "v3.13", false, false)]
    [InlineData("v4.0-beta.1", "v3.13", false, false)]
    [InlineData("v4.0-beta.1", "v3.13", true, true)]
    [InlineData("v4.0", "v4.0-beta.1", false, true)]
    [InlineData("android-9", "v3.13", true, false)]
    [InlineData(null, "v3.13", true, false)]
    [InlineData("v3.14", null, true, false)]
    public void Only_a_newer_version_is_worth_a_notice(string? newest, string? running, bool previews, bool expected) =>
        Assert.Equal(expected, UpdateService.FindNewer(newest, ReleaseTag.TryParse(running), previews) != null);

    [Fact]
    public void The_check_is_due_once_a_day()
    {
        var now = new DateTimeOffset(2027, 1, 10, 12, 0, 0, TimeSpan.Zero);

        Assert.True(UpdateService.IsCheckDue(null, now));
        Assert.False(UpdateService.IsCheckDue(now.AddHours(-23), now));
        Assert.True(UpdateService.IsCheckDue(now.AddHours(-24), now));
        Assert.True(UpdateService.IsCheckDue(now.AddHours(1), now)); // The clock was set back.
    }

    private static HttpClient ClientAnswering(List<string> asked, Func<HttpResponseMessage> answer) =>
        new(new StubHandler(request =>
        {
            asked.Add(request.RequestUri!.AbsoluteUri);
            return answer();
        }));

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
