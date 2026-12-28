using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace OnionHop.Tunnel;

/// <summary>To whom a file or folder belongs, behind every link. .NET tells only what may be done with it.</summary>
[SupportedOSPlatform("linux")]
public readonly partial record struct LinuxFileStatus(uint Owner, uint Group, UnixFileMode Mode)
{
    private const int ThisFolder = -100;
    private const uint OwnerAndRights = 0x1A;

    /// <exception cref="IOException">It cannot be looked at.</exception>
    public static LinuxFileStatus Of(string path)
    {
        if (Statx(ThisFolder, path, 0, OwnerAndRights, out var status) != 0) throw new IOException($"{path} cannot be looked at: {new Win32Exception(Marshal.GetLastPInvokeError()).Message}");
        const int allRights = 0xFFF;
        return new LinuxFileStatus(status.Owner, status.Group, (UnixFileMode)(status.Mode & allRights));
    }

    // This call has the same layout on every processor.
    [LibraryImport("libc", EntryPoint = "statx", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int Statx(int folder, string path, int flags, uint wanted, out FileStatus status);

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
