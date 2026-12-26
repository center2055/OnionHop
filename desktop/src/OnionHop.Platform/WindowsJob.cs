using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace OnionHop.Platform;

/// <summary>
/// Makes Windows end a program and all its children when OnionHop ends, also when it is killed (#87). Tor would end by
/// itself some seconds later, but its bridge program or ArtiHop would not always. Linux and macOS have no such thing.
/// </summary>
[SupportedOSPlatform("windows")]
internal static partial class WindowsJob
{
    private const int ExtendedLimits = 9;
    private const uint KillWhenClosed = 0x2000;

    /// <summary>The program lives until this is disposed. Windows does that for us when our process is gone.</summary>
    public static IDisposable Tie(Process program)
    {
        var job = CreateJobObject(0, 0);
        var limits = new Limits { Flags = KillWhenClosed };
        // If it does not work there is nothing to do about it. The start goes on, because Tor also looks after itself.
        if (!job.IsInvalid && SetInformationJobObject(job, ExtendedLimits, ref limits, Marshal.SizeOf<Limits>())) AssignProcessToJobObject(job, program.Handle);
        return job;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateJobObjectW")]
    private static partial SafeFileHandle CreateJobObject(nint security, nint name);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetInformationJobObject(SafeFileHandle job, int kind, ref Limits limits, int size);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssignProcessToJobObject(SafeFileHandle job, nint process);

    /// <summary>JOBOBJECT_EXTENDED_LIMIT_INFORMATION. Only the flags are used.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Limits
    {
        public long TimeOfProcess;
        public long TimeOfJob;
        public uint Flags;
        public nuint SmallestWorkingSet;
        public nuint LargestWorkingSet;
        public uint MostProcesses;
        public nuint Processors;
        public uint Priority;
        public uint SchedulingClass;
        public ulong ReadCount;
        public ulong WriteCount;
        public ulong OtherCount;
        public ulong ReadBytes;
        public ulong WrittenBytes;
        public ulong OtherBytes;
        public nuint MemoryOfProcess;
        public nuint MemoryOfJob;
        public nuint MostMemoryOfProcess;
        public nuint MostMemoryOfJob;
    }
}
