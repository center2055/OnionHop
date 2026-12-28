using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;
using OnionHop.Core.Computer;

namespace OnionHop.Platform.Windows;

/// <summary>The programs in the start menu, those of the Microsoft Store among them, as Windows shows them in one folder of its own.</summary>
[SupportedOSPlatform("windows")]
internal static partial class WindowsMenu
{
    private const uint NameInFolder = 0x80018001;
    private const uint NameToShow = 0;

    private static readonly Guid AllPrograms = new("1e87508d-89c2-42f0-8a7e-645a0f50ca58");
    private static readonly Guid AsList = new("94f60519-2850-4924-aa5a-d15e84868039");
    private static readonly PropertyKey Target = new(new Guid("b9b4b3fc-2b51-4a42-b5d8-324146afcf25"), 2);

    /// <summary>Empty if this Windows has no such folder. The paths can still go over links.</summary>
    public static async Task<IReadOnlyList<SeenProgram>> ReadAsync()
    {
        var done = new TaskCompletionSource<IReadOnlyList<SeenProgram>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                done.SetResult(Read());
            }
            catch (Exception error) when (error is COMException or InvalidCastException)
            {
                done.SetResult([]);
            }
        })
        { IsBackground = true, Name = "Start menu" };

        // The parts of the desktop only answer a thread of this kind.
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return await done.Task.ConfigureAwait(false);
    }

    private static List<SeenProgram> Read()
    {
        Marshal.ThrowExceptionForHR(SHGetKnownFolderItem(AllPrograms, 0, 0, typeof(IShellItem2).GUID, out var folder));
        folder.BindToHandler(0, AsList, typeof(IEnumShellItems).GUID, out var items);
        var programs = new List<SeenProgram>();
        while (items.Next(1, out var item, out _) == 0 && item is not null)
        {
            item.GetDisplayName(NameToShow, out var name);
            item.GetDisplayName(NameInFolder, out var id);
            var target = item.GetString(Target, out var path) == 0 ? path : null;

            // "Family!App". What has a file and no package is a normal program.
            var package = id.Split('!') is [var family, _] && !id.Contains('\\', StringComparison.Ordinal) ? family : null;
            if (target is not null && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) programs.Add(new SeenProgram(name, target));
            else if (package is not null) programs.Add(new SeenProgram(name, null, package));
        }

        return programs;
    }

    [LibraryImport("shell32.dll")]
    private static partial int SHGetKnownFolderItem(in Guid folder, uint flags, nint user, in Guid kind, out IShellItem2 item);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct PropertyKey(Guid format, uint number)
    {
        private readonly Guid _format = format;
        private readonly uint _number = number;
    }

    /// <summary>The order of the methods is the interface. Those that nobody needs here stand only for their places.</summary>
    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
    [Guid("7e9fb0d3-919f-4307-ab2e-9b1860310c93")]
    internal partial interface IShellItem2
    {
        void BindToHandler(nint context, in Guid handler, in Guid kind, out IEnumShellItems items);
        void GetParent();
        void GetDisplayName(uint form, [MarshalAs(UnmanagedType.LPWStr)] out string name);
        void GetAttributes();
        void Compare();
        void GetPropertyStore();
        void GetPropertyStoreWithCreateObject();
        void GetPropertyStoreForKeys();
        void GetPropertyDescriptionList();
        void Update();
        void GetProperty();
        void GetClassId();
        void GetFileTime();
        void GetInt32();

        [PreserveSig]
        int GetString(in PropertyKey key, [MarshalAs(UnmanagedType.LPWStr)] out string? value);
    }

    [GeneratedComInterface]
    [Guid("70629033-e363-4a28-a567-0db78006e6d7")]
    internal partial interface IEnumShellItems
    {
        [PreserveSig]
        int Next(uint count, out IShellItem2? item, out uint fetched);
    }
}
