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
}
