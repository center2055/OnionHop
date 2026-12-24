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

    [Theory]
    [InlineData(false, null, true)]
    [InlineData(false, 0, true)]
    [InlineData(false, 1, false)]
    // A later version's marker is still a marker.
    [InlineData(false, 2, false)]
    [InlineData(true, null, true)]
    [InlineData(true, 1, true)]
    [InlineData(null, null, true)]
    [InlineData(null, 1, true)]
    public void An_old_off_is_switched_on_once(bool? saved, int? defaultsVersion, bool expected) =>
        Assert.Equal(expected, SystemProxyWish.Resolve(saved, defaultsVersion));

    [Fact]
    public void An_off_chosen_after_that_stays_off()
    {
        var wish = new SystemProxyWish();
        wish.Load(new UserSettings { SystemProxyEnabledByDefault = false }); // As 3.12 saved it.
        Assert.True(wish.Wanted);

        wish.Wanted = false;
        var saved = new UserSettings();
        wish.Save(saved);

        var next = new SystemProxyWish();
        next.Load(saved);
        Assert.False(next.Wanted);
    }
}
