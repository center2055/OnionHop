using System.Runtime.Versioning;
using OnionHop.Platform.Windows;

namespace OnionHop.Tests.Platform;

[SupportedOSPlatform("windows")]
public sealed class WindowsLeftoversTests
{
    public WindowsLeftoversTests() => Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has this firewall.");

    /// <summary>As Windows keeps its rules. 3.x and other programs have some with nearly the same name.</summary>
    [Theory]
    [InlineData("v2.33|Action=Block|Active=TRUE|Dir=Out|Protocol=17|RPort=5353|Name=OnionHop tunnel|", true)]
    [InlineData("v2.33|Action=Allow|Active=TRUE|Dir=In|App=C:\\Program Files\\OnionHop\\OnionHop.exe|Name=OnionHop|", false)]
    [InlineData("v2.33|Action=Allow|Active=TRUE|Dir=In|Name=Another program|Desc=Not the OnionHop tunnel|", false)]
    [InlineData("v2.33|Action=Allow|Active=TRUE|Dir=In|Name=OnionHop tunnel of somebody|", false)]
    [InlineData(null, false)]
    public void Only_our_own_rules_are_leftovers(string? rule, bool isOurs) => Assert.Equal(isOurs, WindowsLeftovers.IsOurs(rule));
}
