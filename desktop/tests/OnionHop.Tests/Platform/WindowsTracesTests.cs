using System.Runtime.Versioning;
using System.Security;
using OnionHop.Core.Computer;
using OnionHop.Platform.Windows;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Platform;

[SupportedOSPlatform("windows")]
public sealed class WindowsTracesTests
{
    public WindowsTracesTests() => Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has this firewall.");

    /// <summary>As Windows keeps its rules. 3.x and other programs have some with nearly the same name.</summary>
    [Theory]
    [InlineData("v2.33|Action=Block|Active=TRUE|Dir=Out|Protocol=17|RPort=5353|Name=OnionHop tunnel|", true)]
    [InlineData("v2.33|Action=Allow|Active=TRUE|Dir=In|App=C:\\Program Files\\OnionHop\\OnionHop.exe|Name=OnionHop|", false)]
    [InlineData("v2.33|Action=Allow|Active=TRUE|Dir=In|Name=Another program|Desc=Not the OnionHop tunnel|", false)]
    [InlineData("v2.33|Action=Allow|Active=TRUE|Dir=In|Name=OnionHop tunnel of somebody|", false)]
    [InlineData(null, false)]
    public void Only_our_own_rules_are_leftovers(string? rule, bool isOurs) => Assert.Equal(isOurs, WindowsTraces.IsOurs(rule));

    /// <summary>The button that lifts a block must not depend on whether the firewall can be read (3.8.3).</summary>
    [Fact]
    public void What_cannot_be_read_does_not_hide_the_rest()
    {
        Assert.Equal(new HelperTraces(false, true, false, TorOnlyState.On), WindowsTraces.Of(() => 0, () => throw new SecurityException("The rules are closed."), TorOnlyState.On));
        Assert.Equal(new HelperTraces(false, true, true, TorOnlyState.Off), WindowsTraces.Of(() => 1, () => false, TorOnlyState.Off));
        Assert.Equal(new HelperTraces(true, false, false, TorOnlyState.Off), WindowsTraces.Of(() => throw new IOException("The sign is closed."), () => true, TorOnlyState.Off));
        Assert.Equal(HelperTraces.None, WindowsTraces.Of(() => null, () => false, TorOnlyState.Off));
    }
}
