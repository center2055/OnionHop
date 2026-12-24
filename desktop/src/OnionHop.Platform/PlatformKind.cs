namespace OnionHop.Platform;

internal static class CurrentSystem
{
    public static bool IsSupported => OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS();
}
