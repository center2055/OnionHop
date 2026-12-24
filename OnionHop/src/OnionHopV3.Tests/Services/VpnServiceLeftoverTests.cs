using OnionHopV3.Core.Platform.Windows;
using OnionHopV3.Core.Services;
using Xunit;

namespace OnionHopV3.Tests.Services;

/// <summary>
/// Other programs bring a sing-box of their own. Only one from OnionHop's own folder may be ended as the
/// leftover of a crashed session. That it is ended is checked by the Windows app test on GitHub.
/// </summary>
public sealed class VpnServiceLeftoverTests
{
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "OnionHop V3");

    [Fact]
    public void A_core_of_OnionHop_is_recognized_by_its_folder()
    {
        Assert.True(VpnService.IsInFolder(Path.Combine(Folder, "vpn", "sing-box.exe"), Folder));
        Assert.True(VpnService.IsInFolder(Path.Combine(Folder, "vpn", "sing-box.exe").ToUpperInvariant(), Folder + Path.DirectorySeparatorChar));
    }

    [Fact]
    public void A_core_of_another_program_is_not_OnionHops()
    {
        Assert.False(VpnService.IsInFolder(Path.Combine(Path.GetTempPath(), "Other VPN", "sing-box.exe"), Folder));
        Assert.False(VpnService.IsInFolder(Path.Combine(Folder + " CLI", "vpn", "sing-box.exe"), Folder));
        Assert.False(VpnService.IsInFolder(null, Folder));
    }

    [Fact]
    public void Only_a_core_whose_OnionHop_is_gone_is_a_leftover()
    {
        WindowsLeftoverTunnel.Entry[] processes =
        [
            new(100, 4, "OnionHopV3.exe"), new(101, 100, "sing-box.exe"),
            new(110, 4, "OnionHopV3.Cli.exe"), new(111, 110, "xray.exe"),
            new(120, 4, "OnionHopV2.exe"), new(121, 120, "sing-box.exe"),
            new(131, 130, "sing-box.exe"),                          // its parent is gone
            new(140, 4, "explorer.exe"), new(141, 140, "XRAY.exe"), // the id of its parent was used again
            new(151, 150, "tor.exe"),
        ];

        Assert.Equal([131, 141], WindowsLeftoverTunnel.FindCores(processes));
    }

    [Fact]
    public void Looking_for_leftovers_works_without_administrator_rights()
    {
        Assert.NotNull(WindowsLeftoverTunnel.FindCores());
        Assert.False(WindowsLeftoverTunnel.HasAdapter("No adapter has this name"));
    }
}
