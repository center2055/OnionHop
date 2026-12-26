namespace OnionHop.Core.Runtime;

/// <summary>Given as a value, so that the text for every system can be tested on every other one.</summary>
public enum SystemKind
{
    Windows,
    Linux,
    MacOS,
}

public static class Systems
{
    public static SystemKind Current { get; } =
        OperatingSystem.IsWindows() ? SystemKind.Windows : OperatingSystem.IsMacOS() ? SystemKind.MacOS : SystemKind.Linux;

    /// <summary>The exact name of the file. With .exe on Linux or macOS nothing is found (#42, #65).</summary>
    public static string ProgramFile(this SystemKind system, string name) => system == SystemKind.Windows ? name + ".exe" : name;
}
