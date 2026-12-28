using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace OnionHop.Helper.Windows;

/// <summary>
/// What the block needs of Windows' filters: a part of fwpmu.h, fwpmtypes.h and fwptypes.h of the Windows SDK 10.0.26100, with
/// the layouts of 64 bit.
/// </summary>
[SupportedOSPlatform("windows")]
internal static unsafe partial class FilterNative
{
    // Layers
    public static readonly Guid LayerIpForwardV4 = new(0xa82acc24, 0x4ee1, 0x4ee1, 0xb4, 0x65, 0xfd, 0x1d, 0x25, 0xcb, 0x10, 0xa4);
    public static readonly Guid LayerIpForwardV6 = new(0x7b964818, 0x19c7, 0x493a, 0xb7, 0x1f, 0x83, 0x2c, 0x36, 0x84, 0xd2, 0x8c);
    public static readonly Guid LayerAleAuthConnectV4 = new(0xc38d57d1, 0x05a7, 0x4c33, 0x90, 0x4f, 0x7f, 0xbc, 0xee, 0xe6, 0x0e, 0x82);
    public static readonly Guid LayerAleAuthConnectV6 = new(0x4a72393b, 0x319f, 0x44bc, 0x84, 0xc3, 0xba, 0x54, 0xdc, 0xb3, 0xb6, 0xb4);
    public static readonly Guid LayerAleAuthRecvAcceptV4 = new(0xe1cd9fe7, 0xf4b5, 0x4273, 0x96, 0xc0, 0x59, 0x2e, 0x48, 0x7b, 0x86, 0x50);
    public static readonly Guid LayerAleAuthRecvAcceptV6 = new(0xa3b42c97, 0x9f04, 0x4672, 0xb8, 0x7e, 0xce, 0xe9, 0xc4, 0x83, 0x25, 0x7f);

    // Conditions
    public static readonly Guid ConditionFlags = new(0x632ce23b, 0x5167, 0x435c, 0x86, 0xd7, 0xe9, 0x03, 0x68, 0x4a, 0xa8, 0x0c);
    public static readonly Guid ConditionAppId = new(0xd78e1e87, 0x8644, 0x4ea5, 0x94, 0x37, 0xd8, 0x09, 0xec, 0xef, 0xc9, 0x71);
    public static readonly Guid ConditionProtocol = new(0x3971ef2b, 0x623e, 0x4f9a, 0x8c, 0xb1, 0x6e, 0x79, 0xb8, 0x06, 0xb9, 0xa7);
    public static readonly Guid ConditionLocalPort = new(0x0c1ba1af, 0x5765, 0x453f, 0xaf, 0x22, 0xa8, 0xf7, 0x91, 0xac, 0x77, 0x5b);
    public static readonly Guid ConditionRemotePort = new(0xc35a604d, 0xd22b, 0x4e1a, 0x91, 0xb4, 0x68, 0xf6, 0x74, 0xee, 0x67, 0x4b);
    public static readonly Guid ConditionRemoteAddress = new(0xb235ae9a, 0x1d64, 0x49b8, 0xa4, 0x4c, 0x5f, 0xf3, 0xd9, 0x09, 0x50, 0x45);
    public static readonly Guid ConditionDestinationAddress = new(0x2d79133b, 0xb390, 0x45c6, 0x86, 0x99, 0xac, 0xac, 0xea, 0xaf, 0xed, 0x33);
    public static readonly Guid ConditionLocalInterface = new(0x4cd62a49, 0x59c3, 0x4969, 0xb7, 0xf3, 0xbd, 0xa5, 0xd3, 0x28, 0x90, 0xa4);
    public static readonly Guid ConditionForwardInterface = new(0x1076b8a5, 0x6323, 0x4c5e, 0x98, 0x10, 0xe8, 0xd3, 0xfc, 0x9e, 0x61, 0x36);

    // FWP_DATA_TYPE
    public const uint TypeEmpty = 0, TypeUInt8 = 1, TypeUInt16 = 2, TypeUInt32 = 3, TypeUInt64 = 4, TypeByteBlob = 12;
    public const uint TypeV4AddrMask = 0x100, TypeV6AddrMask = 0x101;

    // FWP_MATCH_TYPE
    public const uint MatchEqual = 0, MatchFlagsAllSet = 6;

    public const uint ActionBlock = 0x1001, ActionPermit = 0x1002;
    public const uint FlagIsLoopback = 0x00000001;

    /// <summary>Persistent, from the start of the computer on, without the right to overrule, and switched off.</summary>
    public const uint FlagsWithMeaning = 0x1 | 0x2 | 0x8 | 0x20;

    public const uint ErrorFilterNotFound = 0x80320003, ErrorProviderNotFound = 0x80320005, ErrorSublayerNotFound = 0x80320007;

    public const uint AuthnWinNt = 10;

    [StructLayout(LayoutKind.Sequential)]
    public struct DisplayData
    {
        public char* Name;
        public char* Description;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ByteBlob
    {
        public uint Size;
        public byte* Data;
    }

    /// <summary>FWP_VALUE0 and FWP_CONDITION_VALUE0: a type and, up to 32 bits, the value itself, else a pointer to it.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 16)]
    public struct Value
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public byte UInt8;
        [FieldOffset(8)] public ushort UInt16;
        [FieldOffset(8)] public uint UInt32;
        [FieldOffset(8)] public void* Pointer;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct V4AddressAndMask
    {
        // Both in the byte order of the computer.
        public uint Address;
        public uint Mask;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct V6AddressAndMask
    {
        public fixed byte Address[16];
        public byte PrefixLength;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Condition
    {
        public Guid Field;
        public uint MatchType;
        public Value Value;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Session
    {
        public Guid Key;
        public DisplayData Display;
        public uint Flags;
        public uint TransactionWaitMilliseconds;
        public uint ProcessId;
        public void* Sid;
        public char* UserName;
        public int KernelMode;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Provider
    {
        public Guid Key;
        public DisplayData Display;
        public uint Flags;
        public ByteBlob Data;
        public char* ServiceName;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SubLayer
    {
        public Guid Key;
        public DisplayData Display;
        public uint Flags;
        public Guid* ProviderKey;
        public ByteBlob ProviderData;
        public ushort Weight;
    }

    [StructLayout(LayoutKind.Explicit, Size = 200)]
    public struct Filter
    {
        [FieldOffset(0)] public Guid Key;
        [FieldOffset(16)] public DisplayData Display;
        [FieldOffset(32)] public uint Flags;
        [FieldOffset(40)] public Guid* ProviderKey;
        [FieldOffset(48)] public ByteBlob ProviderData;
        [FieldOffset(64)] public Guid LayerKey;
        [FieldOffset(80)] public Guid SubLayerKey;
        [FieldOffset(96)] public Value Weight;
        [FieldOffset(112)] public uint ConditionCount;
        [FieldOffset(120)] public Condition* Conditions;
        [FieldOffset(128)] public uint ActionType;
        [FieldOffset(132)] public Guid ActionFilterType;
        [FieldOffset(152)] public Guid ProviderContextKey;
        [FieldOffset(168)] public Guid* Reserved;
        [FieldOffset(176)] public ulong Id;
        [FieldOffset(184)] public Value EffectiveWeight;
    }

    [LibraryImport("fwpuclnt.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial uint FwpmEngineOpen0(char* server, uint authnService, void* identity, Session* session, nint* engine);

    [LibraryImport("fwpuclnt.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial uint FwpmEngineClose0(nint engine);

    [LibraryImport("fwpuclnt.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial uint FwpmTransactionBegin0(nint engine, uint flags);

    [LibraryImport("fwpuclnt.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial uint FwpmTransactionCommit0(nint engine);

    [LibraryImport("fwpuclnt.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial uint FwpmTransactionAbort0(nint engine);

    [LibraryImport("fwpuclnt.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial uint FwpmProviderAdd0(nint engine, Provider* provider, void* securityDescriptor);

    [LibraryImport("fwpuclnt.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial uint FwpmProviderDeleteByKey0(nint engine, Guid* key);

    [LibraryImport("fwpuclnt.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial uint FwpmProviderGetByKey0(nint engine, Guid* key, Provider** provider);

    [LibraryImport("fwpuclnt.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial uint FwpmSubLayerAdd0(nint engine, SubLayer* subLayer, void* securityDescriptor);

    [LibraryImport("fwpuclnt.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial uint FwpmSubLayerDeleteByKey0(nint engine, Guid* key);

    [LibraryImport("fwpuclnt.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial uint FwpmSubLayerGetByKey0(nint engine, Guid* key, SubLayer** subLayer);

    [LibraryImport("fwpuclnt.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial uint FwpmFilterAdd0(nint engine, Filter* filter, void* securityDescriptor, ulong* id);

    [LibraryImport("fwpuclnt.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial uint FwpmFilterDeleteById0(nint engine, ulong id);

    [LibraryImport("fwpuclnt.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial uint FwpmFilterCreateEnumHandle0(nint engine, void* template, nint* handle);

    [LibraryImport("fwpuclnt.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial uint FwpmFilterEnum0(nint engine, nint handle, uint wanted, Filter*** entries, uint* returned);

    [LibraryImport("fwpuclnt.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial uint FwpmFilterDestroyEnumHandle0(nint engine, nint handle);

    [LibraryImport("fwpuclnt.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial uint FwpmGetAppIdFromFileName0(char* fileName, ByteBlob** appId);

    [LibraryImport("fwpuclnt.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial void FwpmFreeMemory0(void** memory);
}
