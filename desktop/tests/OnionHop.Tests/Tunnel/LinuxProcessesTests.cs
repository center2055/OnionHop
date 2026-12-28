using System.Diagnostics;
using System.Globalization;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Tunnel;

/// <summary>
/// A process that has ended keeps its number until its parent looks at it. In many containers nobody does that, and a killed
/// helper counted as one at work: the next OnionHop left its block standing and said that all was well.
/// </summary>
public sealed class LinuxProcessesTests
{
    [Theory]
    [InlineData("42 (OnionHopHelper) S 1 42 42 0", "OnionHopHelper")]
    [InlineData("42 (OnionHopHelper) R 1 42 42 0", "OnionHopHelper")]
    [InlineData("42 (a) Z (b) S 1 42 42 0", "a) Z (b")]
    [InlineData("42 (OnionHopHelper) Z 1 42 42 0", null)]
    [InlineData("42 (OnionHopHelper) X 1 42 42 0", null)]
    [InlineData("", null)]
    public void Only_a_process_that_lives_has_a_name(string line, string? name) => Assert.Equal(name, LinuxProcesses.LivingName(line));

    [Fact]
    public async Task A_process_that_nobody_takes_away_is_not_at_work()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux has such processes.");
        const string name = "onionhop-ended";
        var folder = Directory.CreateTempSubdirectory("onionhop-test-");
        var program = Path.Combine(folder.FullName, name);
        File.Copy("/bin/sleep", program);

        // The shell becomes a program that does not know of its child.
        using var parent = Process.Start(new ProcessStartInfo("/bin/sh", ["-c", "\"$0\" 600 & echo $!; exec sleep 600", program]) { RedirectStandardOutput = true })!;
        try
        {
            var child = int.Parse((await parent.StandardOutput.ReadLineAsync(TestContext.Current.CancellationToken).AsTask().InTimeAsync())!, CultureInfo.InvariantCulture);
            await Patience.UntilAsync(() => LinuxProcesses.NameOf(child) == name && LinuxProcesses.NameOf(parent.Id) == "sleep");
            Assert.True(LinuxProcesses.HasOneNamed(name));

            using (var process = Process.GetProcessById(child)) process.Kill();

            await Patience.UntilAsync(() => LinuxProcesses.NameOf(child) is null);
            Assert.True(Directory.Exists($"/proc/{child}"));
            Assert.False(LinuxProcesses.HasOneNamed(name));
        }
        finally
        {
            parent.Kill();
            folder.Delete(recursive: true);
        }
    }
}
