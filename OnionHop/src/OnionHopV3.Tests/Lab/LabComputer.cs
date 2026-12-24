using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using OnionHopV3.Tests.Dependencies;
using Xunit;

namespace OnionHopV3.Tests.Lab;

/// <summary>
/// The tests in this folder change real settings of the computer, such as its DNS rules and its system
/// proxy. They only run on the throwaway computers of .github/workflows/system-settings.yml and are
/// skipped everywhere else.
/// </summary>
internal static class LabComputer
{
    public const string OneAfterTheOther = "Lab";

    public static string RepoRoot => PackagingScriptPinTests.RepoRoot();

    /// <summary>Why a test is skipped here, or null on a lab computer with one of these systems.</summary>
    public static string? WhyNot(string[] systems) =>
        Environment.GetEnvironmentVariable("ONIONHOP_LAB") == "1" &&
        Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" &&
        systems.Any(OperatingSystem.IsOSPlatform)
            ? null
            : $"Only runs on the throwaway computers of system-settings.yml, on {string.Join(" and ", systems)}.";

    public static (int ExitCode, string Output, string Errors) Run(string program, params string[] args)
    {
        using var process = Process.Start(new ProcessStartInfo(program, args)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true
        })!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output.Trim(), error.GetAwaiter().GetResult().Trim());
    }

    /// <summary>A port on which nobody listens.</summary>
    public static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    public static bool WaitFor(Func<bool> condition, int seconds)
    {
        for (var waited = Stopwatch.StartNew(); waited.Elapsed.TotalSeconds < seconds; Thread.Sleep(300))
        {
            if (condition())
            {
                return true;
            }
        }

        return condition();
    }
}

[AttributeUsage(AttributeTargets.Method)]
internal sealed class LabFactAttribute : FactAttribute
{
    public LabFactAttribute(params string[] systems) => Skip = LabComputer.WhyNot(systems)!;
}

[AttributeUsage(AttributeTargets.Method)]
internal sealed class LabTheoryAttribute : TheoryAttribute
{
    public LabTheoryAttribute(params string[] systems) => Skip = LabComputer.WhyNot(systems)!;
}

[CollectionDefinition(LabComputer.OneAfterTheOther, DisableParallelization = true)]
public sealed class LabCollection;
