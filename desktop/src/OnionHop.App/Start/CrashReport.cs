using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using OnionHop.Core;
using OnionHop.Core.Log;

namespace OnionHop.App.Start;

/// <summary>What is written when OnionHop crashes. People post it in public, so it goes through the same cleaner as the log.</summary>
internal static class CrashReport
{
    /// <param name="error">What was thrown.</param>
    /// <param name="when">Written with Western digits and calendar on every computer (3.8.3).</param>
    /// <param name="recent">The last lines of the log, cleaned already.</param>
    /// <param name="redactor">Cleans the rest.</param>
    public static string Of(Exception error, DateTimeOffset when, IEnumerable<string> recent, Redactor redactor) => string.Join('\n', [
        "This program has crashed.",
        .. Head(when),
        "",
        redactor.Clean(error.ToString()),
        "",
        .. recent,
        ""]);

    /// <summary>Which program it was, when and where.</summary>
    public static IEnumerable<string> Head(DateTimeOffset when) =>
    [
        $"{Contracts.ProductName} {Version}",
        $"{when.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)} UTC",
        $"{RuntimeInformation.OSDescription}, {RuntimeInformation.OSArchitecture}, .NET {Environment.Version}",
    ];

    /// <summary>Only the newest one is kept. It must never be the reason that something else is not undone.</summary>
    /// <param name="folder">The settings folder.</param>
    /// <param name="report">The text.</param>
    public static void Save(string folder, string report)
    {
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, Contracts.SettingsFiles.CrashReport), report);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // There is nobody left to tell.
        }
    }

    /// <summary>With the start of the commit, because many previews have the same number. The whole one looks like the fingerprint of a relay.</summary>
    private static string Version => typeof(CrashReport).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+') is [var number, { Length: > 8 } commit]
        ? $"{number}+{commit[..8]}"
        : typeof(CrashReport).Assembly.GetName().Version!.ToString(3);
}
