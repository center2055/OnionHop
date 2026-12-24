using System;
using System.IO;
using System.Text.RegularExpressions;

namespace OnionHopV3.Core.Platform.Linux;

public static class LinuxAutoStartService
{
    private static string DesktopFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "autostart", "onionhop.desktop");

    private static string? OwnProgramPath => ProgramPath(
        Environment.ProcessPath, Environment.GetEnvironmentVariable("APPIMAGE"), Environment.GetEnvironmentVariable("APPDIR"));

    public static void Update(bool enabled, bool startMinimized, Action<string> log)
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        try
        {
            var desktopFilePath = DesktopFilePath;
            if (!enabled)
            {
                if (File.Exists(desktopFilePath))
                {
                    File.Delete(desktopFilePath);
                }
                return;
            }

            var exePath = OwnProgramPath;
            if (string.IsNullOrWhiteSpace(exePath))
            {
                log("Auto-start registration failed: executable path unavailable.");
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(desktopFilePath)!);

            var desktopEntry = $"""
                [Desktop Entry]
                Type=Application
                Name=OnionHop
                Exec={ExecValue(exePath, startMinimized)}
                X-GNOME-Autostart-enabled=true
                Hidden=false
                NoDisplay=false
                Comment=Route traffic through Tor
                """;

            File.WriteAllText(desktopFilePath, desktopEntry);
        }
        catch (Exception ex)
        {
            log($"Auto-start registration failed: {ex.Message}");
        }
    }

    /// <summary>
    /// For the start of the app while autostart is on. Up to 3.12 an AppImage registered its temporary mount folder,
    /// and a path with spaces was not quoted. An entry whose program exists is left alone, and in a broken one only
    /// the program is replaced: a desktop's settings may have switched the entry off.
    /// </summary>
    public static void RepairIfBroken(bool startMinimized, Action<string> log)
    {
        try
        {
            if (OperatingSystem.IsLinux() && File.Exists(DesktopFilePath) && OwnProgramPath is { Length: > 0 } program &&
                Repaired(File.ReadAllText(DesktopFilePath), ExecValue(program, startMinimized), File.Exists) is { } repaired)
            {
                File.WriteAllText(DesktopFilePath, repaired);
                log("Auto-start pointed to a program that does not exist and was repaired.");
            }
        }
        catch (Exception ex)
        {
            log($"Auto-start repair failed: {ex.Message}");
        }
    }

    /// <summary>
    /// The path that still works after the next login. An AppImage runs from a mount folder (APPDIR) that is gone when
    /// it ends, and APPIMAGE names its file. Programs started by another AppImage inherit both, so they only count when
    /// this program lies in that folder.
    /// </summary>
    internal static string? ProgramPath(string? processPath, string? appImage, string? appDir) =>
        !string.IsNullOrEmpty(appImage) && !string.IsNullOrEmpty(appDir) &&
        processPath?.StartsWith(appDir.TrimEnd('/') + "/", StringComparison.Ordinal) == true
            ? appImage
            : processPath;

    /// <summary>
    /// Quoted as the desktop entry format asks for: a backslash before " ` $ \, then every backslash doubled because
    /// the value is a string, and % doubled because it starts a field code.
    /// </summary>
    internal static string ExecValue(string program, bool startMinimized) =>
        "\"" + Regex.Replace(program, @"[""`$\\]", @"\$0").Replace(@"\", @"\\").Replace("%", "%%") + "\"" +
        (startMinimized ? " --minimized" : string.Empty);

    /// <summary>The entry with its program replaced, or null when it needs no repair.</summary>
    internal static string? Repaired(string entry, string execValue, Func<string, bool> fileExists)
    {
        var line = Regex.Match(entry, @"^Exec=([^\r\n]*)", RegexOptions.Multiline);
        var word = Regex.Match(line.Groups[1].Value.Replace(@"\\", @"\"), @"^(?:""((?:[^""\\]|\\.)*)""|(/[^\s""]*))");
        if (!word.Success)
        {
            return null;
        }

        var program = word.Groups[2].Success ? word.Groups[2].Value : Regex.Replace(word.Groups[1].Value, @"\\(.)", "$1");
        return !program.StartsWith('/') || fileExists(program.Replace("%%", "%"))
            ? null
            : entry[..line.Index] + "Exec=" + execValue + entry[(line.Index + line.Length)..];
    }
}
