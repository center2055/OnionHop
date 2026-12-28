using System.Diagnostics;
using OnionHop.Core;
using OnionHop.Tests;

namespace OnionHop.App.Tests;

public sealed class OldHelperCallTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("onionhop-start-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Windows can hold a program file for a moment after it has ended. The folder is in the temp folder.
        }
    }

    [Theory]
    [InlineData("--helper-daemon")]
    [InlineData("--helper", "--pipe", "OnionHop.AdminHelper.0123456789abcdef")]
    [InlineData("--pipe", "x")]
    [InlineData("--minimized", "--HELPER")]
    public void The_arguments_of_the_old_helper_are_recognized(params string[] args) => Assert.True(OldHelperCall.IsOne(args));

    [Theory]
    [InlineData]
    [InlineData("--minimized")]
    [InlineData("--shutdown-existing")]
    [InlineData("--help")]
    [InlineData("helper")]
    [InlineData("--helpers")]
    public void Every_other_start_is_a_normal_one(params string[] args) => Assert.False(OldHelperCall.IsOne(args));

    /// <summary>
    /// The task of 3.x runs at every logon with administrator rights. The program is started without the files of Avalonia and
    /// without all that touches the computer, so it fails here as soon as it needs one of them before it looks at the arguments.
    /// </summary>
    [Theory]
    [InlineData("--helper")]
    [InlineData("--helper-daemon")]
    [InlineData("--pipe x")]
    public async Task The_program_ends_at_once_and_without_a_window(string arguments)
    {
        CopyProgramAlone();
        var times = new List<TimeSpan>();
        for (var i = 0; i < 3; i++)
        {
            var clock = Stopwatch.StartNew();
            Assert.Equal((0, ""), await RunAsync(arguments));
            times.Add(clock.Elapsed);
        }

        // The fastest one counts: a virus scanner reads new files at their first start.
        Assert.True(times.Min() < TimeSpan.FromSeconds(1), $"It took {times.Min().TotalSeconds:0.0} seconds.");
    }

    /// <summary>
    /// Otherwise the test above could not fail. The two starts of the uninstaller need the part that touches the computer. It
    /// is missing here, so they are safe on every computer, and the uninstaller hears that nothing was undone.
    /// </summary>
    [Theory]
    [InlineData("--remove-leftovers")]
    [InlineData("--disable-tor-only-mode")]
    public async Task What_the_uninstaller_starts_says_that_it_did_not_work(string arguments)
    {
        CopyProgramAlone();

        Assert.Equal((Contracts.ExitCodes.Failure, ""), await RunAsync(arguments));
    }

    private void CopyProgramAlone()
    {
        // Without the .deps.json .NET takes the files it finds and does not miss the others before they are used.
        var files = Directory.EnumerateFiles(AppContext.BaseDirectory, "OnionHop*").Where(path => !path.EndsWith(".deps.json", StringComparison.Ordinal) && Path.GetFileName(path) != "OnionHop.Platform.dll");
        foreach (var file in files)
        {
            File.Copy(file, Path.Combine(_folder, Path.GetFileName(file)));
        }
    }

    private async Task<(int ExitCode, string Error)> RunAsync(string arguments)
    {
        var program = Path.Combine(_folder, OperatingSystem.IsWindows() ? "OnionHopV3.exe" : "OnionHopV3");
        var start = new ProcessStartInfo(program, arguments) { UseShellExecute = false, RedirectStandardError = true };
        // Without this a missing .NET is a message box that nobody sees.
        start.Environment["DOTNET_DISABLE_GUI_ERRORS"] = "1";
        using var process = Process.Start(start)!;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        limit.CancelAfter(Patience.Limit);
        try
        {
            var error = await process.StandardError.ReadToEndAsync(limit.Token);
            await process.WaitForExitAsync(limit.Token);
            return (process.ExitCode, error);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill();
            }
        }
    }
}
