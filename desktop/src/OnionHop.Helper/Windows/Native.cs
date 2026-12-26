using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace OnionHop.Helper.Windows;

/// <summary>What .NET does not have.</summary>
[SupportedOSPlatform("windows")]
internal static unsafe partial class Native
{
    public const int ExtendedLimitInformation = 9;
    public const uint KillOnJobClose = 0x2000;
    public const uint DnsSettingsVersion1 = 1;
    public const ulong DnsSettingDomain = 0x20;

    /// <summary>The length of the text. With too little room: how much it needs, with the zero at its end. 0: there is no such file.</summary>
    [LibraryImport("kernel32.dll", EntryPoint = "GetShortPathNameW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial int GetShortPathName(string path, char* shortPath, int size);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateJobObjectW", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial nint CreateJobObject(nint security, nint name);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetInformationJobObject(nint job, int kind, JobLimits* limits, int size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool AssignProcessToJobObject(nint job, nint process);

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial nint GetCurrentProcess();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetNamedPipeServerProcessId(SafeHandle pipe, out int process);

    /// <summary>Not in the documentation of Windows, but ipconfig /flushdns calls it.</summary>
    [LibraryImport("dnsapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DnsFlushResolverCache();

    [LibraryImport("iphlpapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial int SetInterfaceDnsSettings(Guid adapter, DnsSettings* settings);

    /// <summary>JOBOBJECT_EXTENDED_LIMIT_INFORMATION. Only the flags are used here.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct JobLimits
    {
        public long ProcessTime;
        public long JobTime;
        public uint Flags;
        public nuint SmallestWorkingSet;
        public nuint LargestWorkingSet;
        public uint Processes;
        public nuint Affinity;
        public uint Priority;
        public uint Scheduling;
        public fixed ulong Counters[6];
        public nuint ProcessMemory;
        public nuint JobMemory;
        public nuint PeakProcessMemory;
        public nuint PeakJobMemory;
    }

    /// <summary>DNS_INTERFACE_SETTINGS. Windows looks only at the values that the flags name.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct DnsSettings
    {
        public uint Version;
        public ulong Flags;
        public char* Domain;
        public char* Servers;
        public char* SearchList;
        public uint Registration;
        public uint RegisterName;
        public uint Multicast;
        public uint AskWithAdapterName;
        public char* ProfileServers;
    }
}
