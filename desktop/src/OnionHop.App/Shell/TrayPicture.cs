using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace OnionHop.App.Shell;

/// <summary>
/// The onion in the tray. Every state has its own shape and not only its own colour, because the bar can be light or dark,
/// macOS shows no colours there, and not everybody can tell green from yellow (#59).
/// </summary>
internal static class TrayPicture
{
    private const double Field = 32;
    private const string Onion = "M16 2.5C16 6 19.2 7.3 22 9.2C26.1 11.8 28.7 15 28.7 18.9C28.7 25.4 23 30.3 16 30.3C9 30.3 3.3 25.4 3.3 18.9C3.3 15 5.9 11.8 10 9.2C12.8 7.3 16 6 16 2.5Z";
    private const string Check = "M10 19L14.5 23.5L22.5 14.5";
    private const string Mark = "M16 11.5V19.5M16 25V25.1";

    /// <param name="tone">Off is an empty onion, on the way a half full one, protected a full one with a check, trouble one with an exclamation mark.</param>
    /// <param name="pixels">The width and the height.</param>
    /// <param name="isTemplate">macOS takes only the shape and colours it itself.</param>
    public static RenderTargetBitmap Draw(StateTone tone, int pixels, bool isTemplate)
    {
        var brush = new SolidColorBrush(isTemplate ? Colors.Black : ColourOf(tone));
        var picture = new RenderTargetBitmap(new PixelSize(pixels, pixels));
        using var context = picture.CreateDrawingContext();
        using var scale = context.PushTransform(Matrix.CreateScale(pixels / Field, pixels / Field));
        var onion = StreamGeometry.Parse(Onion);
        context.DrawGeometry(null, new Pen(brush, 3, lineJoin: PenLineJoin.Round), onion);
        switch (tone)
        {
            case StateTone.Working:
                using (context.PushClip(new Rect(0, Field * 0.58, Field, Field))) context.DrawGeometry(brush, null, onion);
                break;
            case StateTone.Protected:
                context.DrawGeometry(brush, null, Without(onion, Check, 4));
                break;
            case StateTone.Trouble:
                context.DrawGeometry(brush, null, Without(onion, Mark, 4.5));
                break;
        }

        return picture;
    }

    /// <summary>Seen well on a light bar and on a dark one.</summary>
    private static Color ColourOf(StateTone tone) => tone switch
    {
        StateTone.Working => Color.FromRgb(0x94, 0x7C, 0xEE),
        StateTone.Protected => Color.FromRgb(0x2C, 0xA0, 0x62),
        StateTone.Trouble => Color.FromRgb(0xD9, 0x8E, 0x12),
        _ => Color.FromRgb(0x8A, 0x8C, 0x98),
    };

    private static CombinedGeometry Without(Geometry onion, string sign, double line) =>
        new(GeometryCombineMode.Exclude, onion, StreamGeometry.Parse(sign).GetWidenedGeometry(new Pen(Brushes.Black, line, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round)));
}
