using System.Globalization;

namespace OnionHop.Tests.Platform;

/// <summary>
/// The administrator of the test machine, ci/helper-lab.ps1. The tests run as a normal user, as the app does, and ask it
/// by files for what only an administrator can do or see.
/// </summary>
internal static class AdminSide
{
    /// <summary>Only the script sets it, on a machine that is thrown away afterwards.</summary>
    public static string? Folder => RealDesktop.IsDisposable ? Environment.GetEnvironmentVariable("ONIONHOP_HELPER_LAB") : null;

    public static async Task<string> AskAsync(string question)
    {
        var limit = TimeSpan.FromSeconds(60);
        var file = Path.Combine(Folder!, "talk", Guid.NewGuid().ToString("N"));
        await File.WriteAllTextAsync(file + ".tmp", question);
        File.Move(file + ".tmp", file + ".ask");
        await WaitForFileAsync(file + ".answer").WaitAsync(limit);
        return (await File.ReadAllTextAsync(file + ".answer")).Trim();
    }

    /// <summary>Starts the helper as the administrator. The question of Windows cannot be answered on such a machine.</summary>
    /// <returns>As the real question: the inner task ends with the helper.</returns>
    public static async Task<Task<int>> StartHelperAsync(IReadOnlyList<string> startLine)
    {
        var process = await AskAsync($"helper {string.Join(' ', startLine)}");
        return EndAsync(Path.Combine(Folder!, "talk", $"{process}.exit"));

        static async Task<int> EndAsync(string file)
        {
            await WaitForFileAsync(file);
            return int.Parse(await File.ReadAllTextAsync(file), CultureInfo.InvariantCulture);
        }
    }

    private static async Task WaitForFileAsync(string file)
    {
        while (!File.Exists(file)) await Task.Delay(20);
    }
}
