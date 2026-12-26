using System.Diagnostics;

namespace OnionHop.Platform;

public static class ChildPrograms
{
    /// <summary>What the system offers to end a program together with OnionHop. Null: nothing, the engines help themselves.</summary>
    public static Func<Process, IDisposable>? TieToUs => OperatingSystem.IsWindows() ? WindowsJob.Tie : null;
}
