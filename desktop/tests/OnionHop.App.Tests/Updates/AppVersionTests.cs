using OnionHop.App.Updates;
using OnionHop.Core.Settings;

namespace OnionHop.App.Tests.Updates;

public sealed class AppVersionTests
{
    [Theory]
    [InlineData("v4.0", "4.0.0.0", "Finished", 0)]
    [InlineData("v4.0.1", "4.0.1.0", "Finished", 0)]
    [InlineData("v3.8.5.1", "3.8.5.1", "Finished", 0)]
    [InlineData("v4.0.0-beta.2", "4.0.0.0", "Beta", 2)]
    [InlineData("v4.1-rc1", "4.1.0.0", "Candidate", 1)]
    [InlineData("v4.0.0-pre", "4.0.0.0", "Preview", 0)]
    [InlineData("v3.99.4", "3.99.4.0", "Preview", 0)]
    public void A_tag_of_the_desktop_is_a_version(string tag, string number, string stage, int step) =>
        Assert.Equal(new AppVersion(Version.Parse(number), Enum.Parse<VersionStage>(stage), step), AppVersion.Parse(tag));

    /// <summary>3.13: a tag of the Android app was shown as an update for the desktop.</summary>
    [Theory]
    [InlineData("android-v5.0.0")]
    [InlineData("v5.0.0-android")]
    [InlineData("v5.0.0-android.1")]
    [InlineData("v5.0.0-beta-android")]
    [InlineData("android/v5.0.0")]
    [InlineData("5.0.0")]
    [InlineData("V5.0.0")]
    [InlineData("v5")]
    [InlineData("v5.0.0.0.0")]
    [InlineData("v5.0.0 ")]
    [InlineData("v5.0.0\n")]
    [InlineData("v5.0.0-final")]
    [InlineData("v99999999999.0")]
    [InlineData("v٥.٠")]
    [InlineData("nightly")]
    [InlineData("")]
    public void Every_other_tag_is_none(string tag)
    {
        Assert.Null(AppVersion.Parse(tag));
        Assert.Null(AppVersion.Newer("v4.0.0", [tag], UpdateChannel.Preview));
    }

    [Theory]
    [InlineData("v4.0.0", "v4.0.1", "v4.0.1", "v4.0.1")]
    [InlineData("v4.0.0", "v4.10.0 v4.9.0", "v4.10.0", "v4.10.0")]
    [InlineData("v4.0.0", "v4.0.0 v4.0 v3.13.0", null, null)]
    [InlineData("v4.0.0", "v4.1.0-beta.1", null, "v4.1.0-beta.1")]
    [InlineData("v4.0.0", "v4.1.0-beta.1 v4.0.1", "v4.0.1", "v4.1.0-beta.1")]
    [InlineData("v4.0.0", "v4.1.0-rc.1 v4.1.0-beta.12 v4.1.0-beta.2", null, "v4.1.0-rc.1")]
    [InlineData("v4.1.0-beta.2", "v4.1.0-beta.10", null, "v4.1.0-beta.10")]
    [InlineData("v4.1.0-beta.2", "v4.1.0", "v4.1.0", "v4.1.0")]
    [InlineData("v4.1.0", "v4.1.0-rc.3", null, null)]
    [InlineData("v4.0.0", "android-v9.0.0 v9.0.0-android v4.0.2 latest", "v4.0.2", "v4.0.2")]
    [InlineData("v3.99.0", "v4.0.0-beta.1 v3.13.1", null, "v4.0.0-beta.1")]
    [InlineData("v3.13.0", "v3.99.2 v3.13.1", "v3.13.1", "v3.99.2")]
    [InlineData("v3.99.0", "v3.99.1", null, "v3.99.1")]
    [InlineData("v3.99.0", "v3.99.1 v4.0", "v4.0", "v4.0")]
    [InlineData("a build of my own", "v4.0.1", null, null)]
    [InlineData("v4.0.0", "", null, null)]
    public void Only_a_newer_one_is_told_and_an_unfinished_one_only_to_those_who_want_it(string own, string tags, string? stable, string? preview)
    {
        var all = tags.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal((stable, preview), (AppVersion.Newer(own, all, UpdateChannel.Stable), AppVersion.Newer(own, all, UpdateChannel.Preview)));
        Assert.Equal((stable, preview), (AppVersion.Newer(own, all.Reverse(), UpdateChannel.Stable), AppVersion.Newer(own, all.Reverse(), UpdateChannel.Preview)));
    }
}
