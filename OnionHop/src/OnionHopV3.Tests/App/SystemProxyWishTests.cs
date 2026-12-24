using OnionHopV3.App.ViewModels;
using OnionHopV3.Core.Models;
using Xunit;

namespace OnionHopV3.Tests.App;

/// <summary>The "System proxy" switch on Home: what the user wants and what the system does are two things.</summary>
public sealed class SystemProxyWishTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_session_that_sets_no_system_proxy_does_not_change_the_wish(bool wanted)
    {
        // TUN mode, or the scope "local proxy only": connected, and nothing is set in the system.
        var wish = new SystemProxyWish { Wanted = wanted };
        Assert.False(wish.Shown(connected: true, applied: false));

        var saved = new UserSettings();
        wish.Save(saved);
        Assert.Equal(wanted, saved.SystemProxyEnabledByDefault);

        var next = new SystemProxyWish();
        next.Load(saved);
        Assert.Equal(wanted, next.Wanted);
        Assert.Equal(wanted, wish.Shown(connected: false, applied: false));
    }

    [Fact]
    public void While_connected_the_switch_shows_what_the_system_really_does()
    {
        Assert.True(new SystemProxyWish { Wanted = false }.Shown(connected: true, applied: true));
        Assert.False(new SystemProxyWish { Wanted = true }.Shown(connected: true, applied: false));
    }

    [Fact]
    public void A_new_installation_and_settings_without_the_value_mean_on()
    {
        // Without a settings file nothing is loaded, and the first save wrote the initial "off" down for good.
        var wish = new SystemProxyWish();
        Assert.True(wish.Wanted);

        wish.Load(new UserSettings());
        Assert.True(wish.Wanted);
    }
}
