using System.Diagnostics;
using System.Text.Json;
using OnionHop.Core.Runtime;
using static OnionHop.Core.Contracts;

namespace OnionHop.Tests.Cli;

/// <summary>
/// The real program as a script starts it. Only with commands that touch nothing: until a connect it reads no file and asks
/// no part of the system.
/// </summary>
public sealed class ProgramTests : IDisposable
{
    private readonly DirectoryInfo _home = Directory.CreateTempSubdirectory("onionhop-home-");

    public void Dispose() => _home.Delete(recursive: true);

    [Theory]
    [InlineData("version", ExitCodes.Success)]
    [InlineData("help", ExitCodes.Success)]
    [InlineData("status", ExitCodes.Failure)]
    [InlineData("connect --mode vpn", ExitCodes.WrongUsage)]
    [InlineData("nonsense", ExitCodes.WrongUsage)]
    public async Task Ends_with_the_right_code_and_leaves_an_empty_home_empty(string words, int code)
    {
        var (exit, output, errors) = await RunAsync(words, "");
        Assert.Equal(code, exit);
        Assert.NotEqual(code == ExitCodes.Success, output.Length == 0);
        Assert.Equal(code == ExitCodes.Success, errors.Length == 0);
        Assert.Empty(_home.EnumerateFileSystemInfos());
    }

    [Fact]
    public async Task Works_without_a_terminal_and_with_commands_from_a_script()
    {
        var (exit, output, errors) = await RunAsync("", "nonsense\njson on\nstatus\n");
        Assert.Equal(ExitCodes.Success, exit);
        Assert.False(JsonDocument.Parse(output).RootElement.GetProperty(JsonFields.Connected).GetBoolean());
        Assert.StartsWith("Unknown command: nonsense.", errors, StringComparison.Ordinal);
    }

    /// <summary>Servers and routers have no libicu, and .NET does not start without it if this is missing (#89).</summary>
    [Fact]
    public void Needs_no_libicu_89()
    {
        using var config = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, $"{Programs.CommandLine}.runtimeconfig.json")));
        Assert.True(config.RootElement.GetProperty("runtimeOptions").GetProperty("configProperties").GetProperty("System.Globalization.Invariant").GetBoolean());
    }

    /// <summary>The input stays open, so only the signal can end it (#89).</summary>
    [Theory]
    [InlineData("-TERM")]
    [InlineData("-HUP")]
    [InlineData("-INT")]
    [InlineData("-QUIT")]
    public async Task A_signal_ends_the_prompt_89(string signal)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no such signals between programs.");
        using var program = Start("");

        // An answer proves that it listens already.
        await program.StandardInput.WriteLineAsync("version");
        await program.StandardInput.FlushAsync(TestContext.Current.CancellationToken);
        Assert.NotNull(await program.StandardOutput.ReadLineAsync(TestContext.Current.CancellationToken));

        using var kill = Process.Start("kill", [signal, $"{program.Id}"]);
        Assert.Equal(ExitCodes.Success, await EndAsync(program));
        Assert.Contains("received. Stopping...", await program.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    private async Task<(int Exit, string Output, string Errors)> RunAsync(string words, string input)
    {
        using var program = Start(words);
        var (output, errors) = (program.StandardOutput.ReadToEndAsync(), program.StandardError.ReadToEndAsync());
        await program.StandardInput.WriteAsync(input);
        program.StandardInput.Close();
        return (await EndAsync(program), await output, await errors);
    }

    private Process Start(string words)
    {
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, Systems.Current.ProgramFile(Programs.CommandLine)), words.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        start.Environment["HOME"] = _home.FullName;
        return Process.Start(start)!;
    }

    private static async Task<int> EndAsync(Process program)
    {
        try
        {
            using var over = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            over.CancelAfter(TimeSpan.FromSeconds(60));
            await program.WaitForExitAsync(over.Token);
            return program.ExitCode;
        }
        finally
        {
            if (!program.HasExited) program.Kill();
        }
    }
}
