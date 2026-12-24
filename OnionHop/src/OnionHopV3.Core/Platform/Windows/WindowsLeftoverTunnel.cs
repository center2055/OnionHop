using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace OnionHopV3.Core.Platform.Windows;

/// <summary>
/// Finds the program of a tunnel that runs on although the OnionHop that started it has crashed. Every
/// running one belongs to a living OnionHop: the app, its helper, the command line version or OnionHop V2.
/// Works without administrator rights, also for programs that have them.
/// </summary>
internal static class WindowsLeftoverTunnel
{
    internal readonly record struct Entry(int Id, int ParentId, string Name);

    /// <summary>Process ids of sing-box and xray without a living OnionHop above them. Other programs bring
    /// these cores too, so the caller still has to look at the folder.</summary>
    public static IReadOnlyList<int> FindCores() => OperatingSystem.IsWindows() ? FindCores(Snapshot()) : [];

    internal static IReadOnlyList<int> FindCores(IReadOnlyList<Entry> processes)
    {
        // Windows gives the id of an ended process to a new one, so the name of the parent counts as well.
        var onionHops = processes.Where(p => p.Name.StartsWith("OnionHop", StringComparison.OrdinalIgnoreCase)).Select(p => p.Id).ToHashSet();
        return processes
            .Where(p => p.Name.ToLowerInvariant() is "sing-box.exe" or "xray.exe" && !onionHops.Contains(p.ParentId))
            .Select(p => p.Id)
            .ToList();
    }

    /// <summary>Whether a network adapter with OnionHop's name is up.</summary>
    public static bool HasAdapter(string name)
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces().Any(adapter =>
                adapter.OperationalStatus == OperationalStatus.Up && adapter.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase));
        }
        catch (NetworkInformationException)
        {
            return false;
        }
    }

    private static List<Entry> Snapshot()
    {
        var list = new List<Entry>();
        var snapshot = CreateToolhelp32Snapshot(SnapProcess, 0);
        if (snapshot == InvalidHandle)
        {
            return list;
        }

        try
        {
            var entry = new ProcessEntry { Size = (uint)Marshal.SizeOf<ProcessEntry>() };
            for (var more = Process32First(snapshot, ref entry); more; more = Process32Next(snapshot, ref entry))
            {
                list.Add(new Entry((int)entry.ProcessId, (int)entry.ParentProcessId, entry.ExeFile));
            }
        }
        finally
        {
            CloseHandle(snapshot);
        }

        return list;
    }

    private const uint SnapProcess = 0x2;
    private static readonly IntPtr InvalidHandle = new(-1);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry
    {
        public uint Size;
        public uint Usage;
        public uint ProcessId;
        public IntPtr DefaultHeapId;
        public uint ModuleId;
        public uint Threads;
        public uint ParentProcessId;
        public int PriorityClassBase;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string ExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", EntryPoint = "Process32FirstW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Process32First(IntPtr snapshot, ref ProcessEntry entry);

    [DllImport("kernel32.dll", EntryPoint = "Process32NextW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Process32Next(IntPtr snapshot, ref ProcessEntry entry);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
}
