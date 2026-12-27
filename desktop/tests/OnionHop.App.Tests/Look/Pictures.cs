using System.Runtime.InteropServices;
using Avalonia.Media.Imaging;

namespace OnionHop.App.Tests.Look;

internal static class Pictures
{
    /// <summary>All points of a picture, four bytes for each.</summary>
    public static byte[] Bytes(WriteableBitmap picture)
    {
        using var points = picture.Lock();
        var bytes = new byte[points.RowBytes * points.Size.Height];
        Marshal.Copy(points.Address, bytes, 0, bytes.Length);
        return bytes;
    }
}
