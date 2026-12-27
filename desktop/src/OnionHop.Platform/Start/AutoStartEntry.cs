using System.Text.RegularExpressions;
using System.Xml.Linq;
using OnionHop.Core;

namespace OnionHop.Platform.Start;

/// <summary>What each system wants to read to start a program at the logon. Only text, nothing is written here.</summary>
internal static partial class AutoStartEntry
{
    /// <summary>
    /// The path that still works after the next logon. An AppImage runs from a folder (APPDIR) that is gone when it ends, and
    /// APPIMAGE names its file. Programs that another AppImage has started have both too, so they only count when this
    /// program lies in that folder.
    /// </summary>
    public static string? ProgramPath(string? process, string? appImage, string? appFolder) =>
        !string.IsNullOrEmpty(appImage) && !string.IsNullOrEmpty(appFolder) && process?.StartsWith(appFolder.TrimEnd('/') + "/", StringComparison.Ordinal) == true
            ? appImage
            : process;

    public static string ForWindows(string program, bool isMinimized) => $"\"{program}\"{(isMinimized ? $" {Contracts.StartArguments.Minimized}" : "")}";

    public static string ForLinux(string program, bool isMinimized) => $"""
        [Desktop Entry]
        Type=Application
        Name={Contracts.ProductName}
        Exec={LinuxCommand(program, isMinimized)}
        X-GNOME-Autostart-enabled=true
        Hidden=false
        NoDisplay=false
        Comment=Route traffic through Tor

        """.ReplaceLineEndings("\n");

    public static string ForMac(string label, string program, bool isMinimized)
    {
        string[] words = isMinimized ? [program, Contracts.StartArguments.Minimized] : [program];
        var agent = new XElement(
            "dict",
            new XElement("key", "Label"),
            new XElement("string", label),
            new XElement("key", "ProgramArguments"),
            new XElement("array", words.Select(word => new XElement("string", word))),
            new XElement("key", "RunAtLoad"),
            new XElement("true"));
        return $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            {new XElement("plist", new XAttribute("version", "1.0"), agent)}

            """.ReplaceLineEndings("\n");
    }

    /// <summary>
    /// Quoted as the format asks for: a backslash before " ` $ \, then every backslash twice because the value is a text, and
    /// % twice because it begins a placeholder.
    /// </summary>
    internal static string LinuxCommand(string program, bool isMinimized) =>
        "\"" + NeedsBackslash().Replace(program, @"\$0").Replace(@"\", @"\\", StringComparison.Ordinal).Replace("%", "%%", StringComparison.Ordinal) + "\""
        + (isMinimized ? $" {Contracts.StartArguments.Minimized}" : "");

    /// <summary>The program that an entry starts. Null: it was written by somebody else, or it is damaged.</summary>
    public static string? ProgramInWindows(string entry) => WindowsProgram().Match(entry) is { Success: true } found ? found.Groups[1].Value : null;

    /// <summary>Up to 3.12 the path had no quotes, so a blank in it ended it.</summary>
    public static string? ProgramInLinux(string entry)
    {
        var word = LinuxProgram().Match(ExecLine().Match(entry).Groups[1].Value.Replace(@"\\", @"\", StringComparison.Ordinal));
        if (!word.Success) return null;
        var program = word.Groups[2].Success ? word.Groups[2].Value : WithBackslash().Replace(word.Groups[1].Value, "$1");
        return program.StartsWith('/') ? program.Replace("%%", "%", StringComparison.Ordinal) : null;
    }

    public static string? ProgramInMac(string entry)
    {
        try
        {
            return XDocument.Parse(entry).Descendants("array").Elements("string").FirstOrDefault()?.Value;
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }
    }

    /// <summary>Only the program is replaced: the settings of a desktop may have switched the entry off.</summary>
    public static string WithLinuxProgram(string entry, string program, bool isMinimized) =>
        ExecLine().Replace(entry, _ => $"Exec={LinuxCommand(program, isMinimized)}", 1);

    [GeneratedRegex(@"[""`$\\]")]
    private static partial Regex NeedsBackslash();

    [GeneratedRegex(@"\\(.)")]
    private static partial Regex WithBackslash();

    [GeneratedRegex(@"^\s*""([^""]+)""")]
    private static partial Regex WindowsProgram();

    [GeneratedRegex(@"^Exec=([^\r\n]*)", RegexOptions.Multiline)]
    private static partial Regex ExecLine();

    [GeneratedRegex(@"^(?:""((?:[^""\\]|\\.)*)""|(/[^\s""]*))")]
    private static partial Regex LinuxProgram();
}
