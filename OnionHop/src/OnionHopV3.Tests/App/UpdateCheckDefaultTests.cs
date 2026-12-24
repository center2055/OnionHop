using OnionHopV3.App.ViewModels;
using Xunit;

namespace OnionHopV3.Tests.App;

/// <summary>
/// The update check is on by default since 3.13. Every settings file saved before carries "off", chosen or not, so
/// that one is switched on once; an "off" saved afterwards is the user's choice.
/// </summary>
public sealed class UpdateCheckDefaultTests
{
    [Theory]
    [InlineData(false, null, true)]
    [InlineData(false, 0, true)]
    [InlineData(false, 1, false)]
    [InlineData(true, null, true)]
    [InlineData(true, 1, true)]
    public void An_old_off_is_switched_on_once(bool saved, int? defaultsVersion, bool expected) =>
        Assert.Equal(expected, AppStateViewModel.ResolveUpdateCheck(saved, defaultsVersion));
}
