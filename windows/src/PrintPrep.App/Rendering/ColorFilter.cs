using System.Globalization;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PrintPrep.Core;

namespace PrintPrep.App.Rendering;

/// <summary>
/// Black and white, brightness and contrast, baked into the pixels so the preview and the printed
/// page match. Same maths as the Android app's colour matrix (SheetRenderer.colorFilter).
/// </summary>
public static class ColorFilter
{
    private static (bool Gray, double Contrast, double Offset) Params(PrintSettings s)
    {
        var gray = s.Color != ColorMode.Color;
        var c = Math.Clamp(s.Contrast, 0.3, 3);
        if (s.Color == ColorMode.BwDocument) c *= 2.5;
        var b = Math.Clamp(s.Brightness, -1, 1) * 255;
        return (gray, c, (1 - c) * 128 + b);
    }

    public static bool IsActive(PrintSettings s)
    {
        var gray = s.Color != ColorMode.Color;
        var c = Math.Clamp(s.Contrast, 0.3, 3);
        var b = Math.Clamp(s.Brightness, -1, 1) * 255;
        return gray || Math.Abs(c - 1) >= 0.01 || Math.Abs(b) >= 0.5;
    }

    /// <summary>Cache key for the filter's settings.</summary>
    public static string Key(PrintSettings s) =>
        string.Create(CultureInfo.InvariantCulture, $"{s.Color}|{s.Contrast:F3}|{s.Brightness:F3}");

    public static BitmapSource Apply(BitmapSource src, PrintSettings s)
    {
        if (!IsActive(s)) return src;
        var (gray, c, t) = Params(s);

        var bgra = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
        int w = bgra.PixelWidth, h = bgra.PixelHeight, stride = w * 4;
        var px = new byte[stride * h];
        bgra.CopyPixels(px, stride, 0);

        // A lookup table per channel value is much faster than the maths per pixel.
        var lut = new byte[256];
        for (var v = 0; v < 256; v++) lut[v] = (byte)Math.Clamp((int)Math.Round(c * v + t), 0, 255);

        for (var i = 0; i < px.Length; i += 4)
        {
            if (gray)
            {
                // Android's ColorMatrix.setSaturation(0) weights.
                var y = (int)Math.Round(0.072 * px[i] + 0.715 * px[i + 1] + 0.213 * px[i + 2]);
                var g = lut[Math.Clamp(y, 0, 255)];
                px[i] = g;
                px[i + 1] = g;
                px[i + 2] = g;
            }
            else
            {
                px[i] = lut[px[i]];
                px[i + 1] = lut[px[i + 1]];
                px[i + 2] = lut[px[i + 2]];
            }
        }

        var result = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, stride);
        result.Freeze();
        return result;
    }
}
