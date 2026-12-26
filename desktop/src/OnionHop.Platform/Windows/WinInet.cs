using System.Collections.Immutable;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace OnionHop.Platform.Windows;

/// <summary>What Windows keeps for one connection, as it says it.</summary>
internal sealed record ConnectionProxy(ProxyFlags Flags, string? Server, string? Bypass, string? AutoConfigUrl);

[Flags]
internal enum ProxyFlags
{
    None = 0,
    Direct = 1,
    Server = 2,
    AutoConfigUrl = 4,
    AutoDetect = 8,
}

/// <summary>The proxy setting of Windows. Fails with an <see cref="IOException"/>.</summary>
internal interface IWinInet
{
    /// <summary>The names of the VPN and dial-up connections. Each has a proxy of its own.</summary>
    ImmutableArray<string> ListDialUps();

    /// <param name="dialUp">Null: the setting for all other networks.</param>
    ConnectionProxy Read(string? dialUp);

    void Write(string? dialUp, ConnectionProxy proxy);

    /// <summary>Tells the programs that are running.</summary>
    void Notify();
}

/// <summary>
/// The way through WinINET and not through the registry: Windows keeps the setting there twice, in readable values and in
/// a block of its own that wins, and only this keeps both the same.
/// </summary>
internal sealed unsafe partial class WinInet : IWinInet
{
    private const int OptionRefresh = 37;
    private const int OptionSettingsChanged = 39;
    private const int OptionPerConnection = 75;

    private const int FlagsOption = 1;
    private const int ServerOption = 2;
    private const int BypassOption = 3;
    private const int AutoConfigUrlOption = 4;

    /// <summary>The flags as the settings page of Windows shows them. The plain ones hide a part since Internet Explorer 8.</summary>
    private const int FlagsOfUiOption = 10;

    private const int TooSmall = 603;

    public ImmutableArray<string> ListDialUps()
    {
        var size = 0;
        var error = RasEnumEntries(0, 0, null, ref size, out var count);

        // Any other error means that Windows cannot use such connections at all, so none of them can be on.
        if (error != TooSmall) return [];

        var entries = new RasEntryName[Math.Max(1, size / sizeof(RasEntryName))];
        fixed (RasEntryName* first = entries)
        {
            first->Size = sizeof(RasEntryName);
            error = RasEnumEntries(0, 0, first, ref size, out count);
        }

        if (error != 0) throw Problem(error);
        var names = ImmutableArray.CreateBuilder<string>(count);
        foreach (ref var entry in entries.AsSpan(0, count))
        {
            fixed (char* name = entry.Name) names.Add(new string(name));
        }

        return names.ToImmutable();
    }

    public ConnectionProxy Read(string? dialUp)
    {
        ReadOnlySpan<int> wanted = [FlagsOfUiOption, ServerOption, BypassOption, AutoConfigUrlOption];
        var options = stackalloc PerConnectionOption[wanted.Length];
        for (var i = 0; i < wanted.Length; i++) options[i] = new PerConnectionOption { Id = wanted[i] };
        fixed (char* name = dialUp)
        {
            var list = new PerConnectionOptions { Size = sizeof(PerConnectionOptions), Connection = name, Count = wanted.Length, Options = options };
            var size = sizeof(PerConnectionOptions);
            if (!InternetQueryOption(0, OptionPerConnection, &list, ref size)) throw Problem(Marshal.GetLastPInvokeError());
        }

        return new ConnectionProxy((ProxyFlags)options[0].Number, Take(options[1].Text), Take(options[2].Text), Take(options[3].Text));
    }

    public void Write(string? dialUp, ConnectionProxy proxy)
    {
        fixed (char* name = dialUp, server = proxy.Server, bypass = proxy.Bypass, autoConfigUrl = proxy.AutoConfigUrl)
        {
            var options = stackalloc PerConnectionOption[]
            {
                new() { Id = FlagsOption, Number = (int)proxy.Flags },
                new() { Id = ServerOption, Text = server },
                new() { Id = BypassOption, Text = bypass },
                new() { Id = AutoConfigUrlOption, Text = autoConfigUrl },
            };
            var list = new PerConnectionOptions { Size = sizeof(PerConnectionOptions), Connection = name, Count = 4, Options = options };
            if (!InternetSetOption(0, OptionPerConnection, &list, sizeof(PerConnectionOptions))) throw Problem(Marshal.GetLastPInvokeError());
        }
    }

    public void Notify()
    {
        if (!InternetSetOption(0, OptionSettingsChanged, null, 0) || !InternetSetOption(0, OptionRefresh, null, 0))
        {
            throw Problem(Marshal.GetLastPInvokeError());
        }
    }

    private static string? Take(char* text)
    {
        if (text is null) return null;
        var copy = new string(text);
        Marshal.FreeHGlobal((nint)text);
        return copy.Length == 0 ? null : copy;
    }

    private static IOException Problem(int error) => new($"Windows refused the proxy setting: {new Win32Exception(error).Message} ({error})");

    [LibraryImport("wininet.dll", EntryPoint = "InternetQueryOptionW", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool InternetQueryOption(nint internet, int option, void* buffer, ref int size);

    [LibraryImport("wininet.dll", EntryPoint = "InternetSetOptionW", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool InternetSetOption(nint internet, int option, void* buffer, int size);

    [LibraryImport("rasapi32.dll", EntryPoint = "RasEnumEntriesW")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int RasEnumEntries(nint reserved, nint phoneBook, RasEntryName* entries, ref int size, out int count);

    [StructLayout(LayoutKind.Sequential)]
    private struct PerConnectionOptions
    {
        public int Size;
        public char* Connection;
        public int Count;
        public int Problem;
        public PerConnectionOption* Options;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct PerConnectionOption
    {
        [FieldOffset(0)]
        public int Id;

        // Aligned for a pointer, which is why this program exists only for 64 bits.
        [FieldOffset(8)]
        public int Number;

        [FieldOffset(8)]
        public char* Text;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RasEntryName
    {
        public int Size;
        public fixed char Name[257];
        public int Flags;
        public fixed char PhoneBook[261];
    }
}
