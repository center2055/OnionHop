using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using OnionHop.Tunnel;

namespace OnionHop.Helper.Linux;

/// <summary>
/// Linux does not end a tunnel program together with the helper that has started it, and keeps the rules for its routes. So
/// a second process waits for the end of the helper. After a good end there is nothing to do for it, and after one by force
/// it puts everything back but the block.
/// </summary>
[SupportedOSPlatform("linux")]
internal static class LinuxWatcher
{
    private const string Word = "watch";

    public static bool IsMeant(IReadOnlyList<string> arguments) => arguments is [Word];

    /// <summary>The kernel closes the input of the watcher when this process ends, in whatever way.</summary>
    /// <returns>Dispose of it when the helper is done.</returns>
    public static Process Start(string self)
    {
        var start = new ProcessStartInfo(self, [Word]) { WorkingDirectory = "/", UseShellExecute = false, RedirectStandardInput = true };
        start.Environment.Clear();
        foreach (var (name, value) in LinuxTools.Variables) start.Environment[name] = value;
        return Process.Start(start)!;
    }

    public static async Task RunAsync()
    {
        // Under a name of its own, so that whoever ends all helpers by their name does not end this one.
        await File.WriteAllTextAsync("/proc/self/comm", LinuxFolders.WatcherName).ConfigureAwait(false);
        var helper = LinuxNative.Parent();
        LinuxNative.KeepFilesFromOthers();
        using var end = PosixSignalRegistration.Create(PosixSignal.SIGTERM, signal => signal.Cancel = true);
        using var input = Console.OpenStandardInput();
        while (await input.ReadAsync(new byte[1]).ConfigureAwait(false) > 0)
        {
            // Nothing is ever said here.
        }

        EndChildrenOf(helper);
        var parts = new LinuxParts(Environment.ProcessPath!, LinuxFolders.OfThisComputer);
        using var folder = parts.Folder;
        if (await folder.TakeAsync(CancellationToken.None).ConfigureAwait(false)) await parts.CleanUp.AfterEarlierHelperAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// They go on without it: nft never notices that nobody reads any more what it says, and one that loads rules right now
    /// would be done after the clean-up. The helper has made a session of its own, and all of them are in it.
    /// </summary>
    private static void EndChildrenOf(int helper)
    {
        using var self = Process.GetCurrentProcess();
        if (self.SessionId != helper) return;
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                if (process.SessionId == helper && process.Id != helper && process.Id != self.Id) process.Kill();
            }
        }
    }
}
