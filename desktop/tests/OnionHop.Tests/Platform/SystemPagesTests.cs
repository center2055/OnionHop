using OnionHop.Core.Runtime;
using OnionHop.Platform;

namespace OnionHop.Tests.Platform;

public sealed class SystemPagesTests
{
    [Theory]
    [InlineData(SystemKind.Windows, SystemPage.Network, null, "ms-settings:network-status")]
    [InlineData(SystemKind.Windows, SystemPage.Clock, null, "ms-settings:dateandtime")]
    [InlineData(SystemKind.MacOS, SystemPage.Network, null, "/usr/bin/open x-apple.systempreferences:com.apple.Network-Settings.extension")]
    [InlineData(SystemKind.MacOS, SystemPage.Clock, null, "/usr/bin/open x-apple.systempreferences:com.apple.Date-Time-Settings.extension")]
    [InlineData(SystemKind.Linux, SystemPage.Network, "KDE", "systemsettings kcm_networkmanagement")]
    [InlineData(SystemKind.Linux, SystemPage.Clock, "KDE", "systemsettings kcm_clock")]
    [InlineData(SystemKind.Linux, SystemPage.Network, "ubuntu:GNOME", "gnome-control-center network, cinnamon-settings network, nm-connection-editor")]
    [InlineData(SystemKind.Linux, SystemPage.Clock, null, "gnome-control-center datetime, cinnamon-settings calendar, xfce4-settings-manager")]
    public void Every_system_has_its_own_way_to_its_settings(SystemKind system, SystemPage page, string? desktop, string commands) =>
        Assert.Equal(commands, string.Join(", ", SystemPages.Commands(system, page, desktop).Select(command => $"{command.Program} {command.Argument}".TrimEnd())));

    /// <summary>On Windows the shell would start a file or a program just as well.</summary>
    [Theory]
    [InlineData("http://example.com/")]
    [InlineData("file:///C:/Windows/notepad.exe")]
    [InlineData("ms-settings:network-status")]
    public void Only_a_website_with_encryption_is_opened(string address) => Assert.False(SystemPages.Open(new Uri(address)));
}
