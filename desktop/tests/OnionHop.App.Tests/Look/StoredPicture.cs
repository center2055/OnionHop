using System.Globalization;
using Avalonia.Media.Imaging;

namespace OnionHop.App.Tests.Look;

/// <summary>
/// Compares a picture with the stored one, which comes from Windows. Not single points are compared but small fields: their
/// average is the same as long as every letter and every line is where it was and has its colour.
/// </summary>
internal static class StoredPicture
{
    /// <summary>Points on each side of a field.</summary>
    private const int Field = 8;

    /// <summary>How far the average of a field may be off, of 255.</summary>
    internal const double OnWindows = 6;

    /// <summary>
    /// Linux and macOS put the same letters at the same places, but draw them lighter or darker. The worst field on Linux
    /// was off by 20. So there only what is missing, has moved or has another colour is found.
    /// </summary>
    internal const double Elsewhere = 26;

    public static void Compare(string name, WriteableBitmap now)
    {
        var path = Path.Combine(AppSource.Desktop, "tests", "OnionHop.App.Tests", "Pictures", $"{name}.png");
        if (Environment.GetEnvironmentVariable("ONIONHOP_NEW_PICTURES") == "1")
        {
            now.Save(path, new PngBitmapEncoderOptions());
            return;
        }

        // Both go through the same file format, which keeps the colours in another order than the screen.
        using var written = new MemoryStream();
        now.Save(written, new PngBitmapEncoderOptions());
        written.Position = 0;
        using var file = File.OpenRead(path);
        using var stored = WriteableBitmap.Decode(file);
        using var read = WriteableBitmap.Decode(written);
        Assert.Equal(stored.PixelSize, read.PixelSize);
        if (Difference(Pictures.Bytes(stored), Pictures.Bytes(read), stored.PixelSize.Width, OperatingSystem.IsWindows() ? OnWindows : Elsewhere) is not { } difference) return;

        // Beside the test program, so that CI can keep it.
        var folder = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "pictures")).FullName;
        now.Save(Path.Combine(folder, $"{name}.png"), new PngBitmapEncoderOptions());
        Assert.Fail($"{name} looks different: {difference}. The new one lies in {folder}.");
    }

    /// <summary>Null: there is none that anybody could see.</summary>
    internal static string? Difference(byte[] stored, byte[] now, int width, double tolerance)
    {
        var height = stored.Length / 4 / width;
        var (fields, worst, place) = (0, 0.0, "");
        for (var top = 0; top < height; top += Field)
        {
            for (var left = 0; left < width; left += Field)
            {
                var off = Enumerable.Range(0, 3).Max(colour => Math.Abs(Average(stored, colour) - Average(now, colour)));
                if (off <= tolerance) continue;
                fields++;
                if (off > worst) (worst, place) = (off, $"{left}, {top}");

                double Average(byte[] bytes, int colour)
                {
                    var (sum, count) = (0, 0);
                    for (var y = top; y < Math.Min(top + Field, height); y++)
                    {
                        for (var x = left; x < Math.Min(left + Field, width); x++, count++) sum += bytes[(((y * width) + x) * 4) + colour];
                    }

                    return (double)sum / count;
                }
            }
        }

        return fields == 0 ? null : string.Create(CultureInfo.InvariantCulture, $"{fields} fields, the worst at {place} by {worst:0.0}");
    }
}
