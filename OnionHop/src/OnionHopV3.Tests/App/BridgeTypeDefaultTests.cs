using OnionHopV3.App.ViewModels;
using OnionHopV3.Core.Models;
using Xunit;

namespace OnionHopV3.Tests.App;

/// <summary>
/// "obfs4" was the default bridge type and is saved for everyone, and Smart Connect ignored it. Now
/// that Smart Connect tries the saved type first, an "obfs4" from before becomes "automatic" once; one
/// saved afterwards is the user's choice.
/// </summary>
public sealed class BridgeTypeDefaultTests
{
    [Theory]
    [InlineData(null, true, "obfs4", true)]
    [InlineData(0, true, "obfs4", true)]
    // With Smart Connect off the type always counted, so it was worth choosing.
    [InlineData(null, false, "obfs4", false)]
    [InlineData(0, false, "obfs4", false)]
    [InlineData(1, true, "obfs4", false)]
    [InlineData(1, false, "obfs4", false)]
    // A later version's marker is still a marker.
    [InlineData(2, true, "obfs4", false)]
    [InlineData(null, true, "automatic", false)]
    [InlineData(null, false, "automatic", false)]
    [InlineData(1, true, "automatic", false)]
    [InlineData(null, true, "snowflake", false)]
    [InlineData(null, false, "snowflake", false)]
    [InlineData(1, true, "snowflake", false)]
    [InlineData(null, true, "custom", false)]
    [InlineData(null, true, "", false)]
    public void Only_an_obfs4_that_Smart_Connect_ignored_so_far_is_switched(
        int? savedDefaultsVersion, bool smartConnect, string bridgeType, bool switched)
    {
        Assert.Equal(switched, AppStateViewModel.IsOldBridgeTypeDefault(savedDefaultsVersion, smartConnect, bridgeType));
    }

    [Fact]
    public void An_obfs4_saved_by_this_version_stays()
    {
        Assert.False(AppStateViewModel.IsOldBridgeTypeDefault(
            UserSettings.CurrentBridgeTypeDefaultsVersion, smartConnect: true, "obfs4"));
    }
}
