using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace OnionHop.Helper.Linux;

/// <summary>What .NET does not have.</summary>
[SupportedOSPlatform("linux")]
internal static unsafe partial class LinuxNative
{
    private const int ThisFolder = -100;
    private const uint OwnerAndRights = 0x1A;

    /// <summary>Of a file or folder, behind every link.</summary>
    /// <exception cref="IOException">It cannot be looked at.</exception>
    public static (uint Owner, uint Group, UnixFileMode Mode) StatusOf(string path)
    {
        // This call has the same layout on every processor.
        var status = new FileStatus();
        if (Statx(ThisFolder, path, 0, OwnerAndRights, &status) != 0) throw new IOException($"{path} cannot be looked at: {LastError()}");
        const int allRights = 0xFFF;
        return (status.Owner, status.Group, (UnixFileMode)(status.Mode & allRights));
    }

    /// <summary>The group of this process and nothing else. No other one stays with it.</summary>
    /// <exception cref="IOException">Only root can do that.</exception>
    public static void EnterGroup(uint group)
    {
        if (SetGroups(0, null) != 0 || SetGroup(group, group, group) != 0) throw new IOException($"The sign was refused: {LastError()}");
    }

    /// <summary>This process becomes the program, with the same number and the same variables. Returns only if that fails.</summary>
    /// <exception cref="IOException">Always.</exception>
    public static void Become(string program, IReadOnlyList<string> arguments)
    {
        // It never comes back, so nobody has to free the texts.
        var line = (byte**)NativeMemory.AllocZeroed((nuint)arguments.Count + 2, (nuint)sizeof(byte*));
        line[0] = (byte*)Marshal.StringToCoTaskMemUTF8(program);
        for (var i = 0; i < arguments.Count; i++) line[i + 1] = (byte*)Marshal.StringToCoTaskMemUTF8(arguments[i]);
        Execute(line[0], line);
        throw new IOException($"{program} cannot be started: {LastError()}");
    }

    /// <summary>From here on nobody else can read the files and folders that this process makes.</summary>
    public static void KeepFilesFromOthers() => _ = SetMask(0x3F);

    /// <summary>Keys such as Ctrl+C in a terminal do not reach this process and its children any more.</summary>
    public static void LeaveTerminal() => _ = SetSession();

    [LibraryImport("libc", EntryPoint = "setsid")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int SetSession();

    [LibraryImport("libc", EntryPoint = "umask")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial uint SetMask(uint rights);

    [LibraryImport("libc", EntryPoint = "getppid")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    public static partial int Parent();

    [LibraryImport("libc", EntryPoint = "statx", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int Statx(int folder, string path, int flags, uint wanted, FileStatus* status);

    [LibraryImport("libc", EntryPoint = "setgroups", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int SetGroups(nuint count, uint* groups);

    [LibraryImport("libc", EntryPoint = "setresgid", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int SetGroup(uint real, uint effective, uint saved);

    [LibraryImport("libc", EntryPoint = "execv", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int Execute(byte* program, byte** line);

    private static string LastError() => new Win32Exception(Marshal.GetLastPInvokeError()).Message;

    /// <summary>The beginning of what the kernel writes, with room for the rest.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct FileStatus
    {
        [FieldOffset(20)]
        public uint Owner;

        [FieldOffset(24)]
        public uint Group;

        [FieldOffset(28)]
        public ushort Mode;
    }
}
