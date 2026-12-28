using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using static OnionHop.Helper.Windows.FilterNative;

namespace OnionHop.Helper.Windows;

/// <summary>Memory for the structures of one call. All of it is given back together.</summary>
[SupportedOSPlatform("windows")]
internal sealed unsafe class NativeRoom : IDisposable
{
    private readonly List<nint> _blocks = [];

    /// <summary>Filled with zeros.</summary>
    public byte* Bytes(int size)
    {
        var block = NativeMemory.AllocZeroed((nuint)size);
        _blocks.Add((nint)block);
        return (byte*)block;
    }

    public T* New<T>() where T : unmanaged => (T*)Bytes(sizeof(T));

    public T* Copy<T>(T value) where T : unmanaged
    {
        var copy = New<T>();
        *copy = value;
        return copy;
    }

    public char* Text(string text)
    {
        var copy = (char*)Bytes((text.Length + 1) * sizeof(char));
        text.CopyTo(new Span<char>(copy, text.Length));
        return copy;
    }

    public ByteBlob Blob(ReadOnlySpan<byte> data)
    {
        var copy = Bytes(data.Length);
        data.CopyTo(new Span<byte>(copy, data.Length));
        return new ByteBlob { Size = (uint)data.Length, Data = copy };
    }

    public void Dispose()
    {
        foreach (var block in _blocks) NativeMemory.Free((void*)block);
    }
}
