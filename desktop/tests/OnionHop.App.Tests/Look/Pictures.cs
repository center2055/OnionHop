using System.Runtime.InteropServices;
using Avalonia.Media;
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

    /// <summary>The colour of one point. The pictures in memory begin with red.</summary>
    public static Color Point(byte[] bytes, int place) => Color.FromRgb(bytes[place * 4], bytes[(place * 4) + 1], bytes[(place * 4) + 2]);

    /// <summary>From 1 for the same colour to 21 for black on white, as the rules for readable pages count it.</summary>
    public static double Contrast(Color one, Color other)
    {
        var (light, dark) = (Math.Max(Light(one), Light(other)), Math.Min(Light(one), Light(other)));
        return (light + 0.05) / (dark + 0.05);

        static double Light(Color colour) => (0.2126 * Part(colour.R)) + (0.7152 * Part(colour.G)) + (0.0722 * Part(colour.B));

        static double Part(byte value) => value / 255.0 is var part && part <= 0.04045 ? part / 12.92 : Math.Pow((part + 0.055) / 1.055, 2.4);
    }
}
