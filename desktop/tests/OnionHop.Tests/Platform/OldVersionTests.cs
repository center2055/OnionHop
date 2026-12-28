using System.Diagnostics;
using System.Runtime.Versioning;
using OnionHop.Core.Runtime;
using OnionHop.Platform;
using OnionHop.Platform.Windows;

namespace OnionHop.Tests.Platform;

public sealed class OldVersionTests
{
    [Theory]
    [InlineData("3.13.0", true)]
    [InlineData("3.7", true)]
    [InlineData("3.99", false)]
    [InlineData("4.0", false)]
    [InlineData("1.0", false)]
    public void Only_a_3_that_is_not_our_preview_is_an_old_one(string version, bool isOld) => Assert.Equal(isOld, OldVersion.IsOld(Version.Parse(version)));

    /// <summary>The program itself has no version outside of Windows, but the library beside it has one everywhere.</summary>
    [Fact]
    public void The_version_of_a_program_is_that_of_the_library_beside_it()
    {
        var program = Path.Combine(AppContext.BaseDirectory, Systems.Current.ProgramFile("OnionHop.Tests"));

        var version = OldVersion.VersionOf(program);

        Assert.NotNull(version);
        Assert.False(OldVersion.IsOld(version));
        Assert.Null(OldVersion.VersionOf(Path.Combine(AppContext.BaseDirectory, "SomethingElse.exe")));
    }

    /// <summary>By this the helper of 3.x, which can run all day, is told from its window. The tests have none.</summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void A_program_without_a_window_is_told_from_one_that_has_one()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only there the helper of 3.x has the name of the program.");

        Assert.False(WindowsProcess.HasWindow(Environment.ProcessId));
        Assert.Contains(Process.GetProcesses(), process => WindowsProcess.HasWindow(process.Id));
    }

    /// <summary>The answer depends on the computer, so only that there is one is tested.</summary>
    [Fact]
    public void Looking_for_one_never_fails() => _ = OldVersion.IsOpen();
}
