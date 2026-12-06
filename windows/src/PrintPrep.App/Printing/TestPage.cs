using System.Globalization;
using System.Windows;
using System.Windows.Media;
using PrintPrep.App.Rendering;

namespace PrintPrep.App.Printing;

/// <summary>
/// A one-page A4 check of the printer and its driver: colour and grey bars, a millimetre ruler and
/// a frame 5 mm in from the edge, so you can see colour, alignment and what the driver crops.
/// </summary>
public static class TestPage
{
    public static Size A4 => new(210 * SheetRenderer.DipPerMm, 297 * SheetRenderer.DipPerMm);

    public static DrawingGroup Draw(string printerName)
    {
        const double k = SheetRenderer.DipPerMm;
        var size = A4;
        var group = new DrawingGroup();
        using (var dc = group.Open())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(size));

            // Frame 5 mm in from each edge, and a thinner one at 3 mm (the "Minimum" margin).
            dc.DrawRectangle(null, new Pen(Brushes.Black, 0.3 * k), new Rect(5 * k, 5 * k, 200 * k, 287 * k));
            dc.DrawRectangle(null, new Pen(Brushes.Gray, 0.15 * k), new Rect(3 * k, 3 * k, 204 * k, 291 * k));

            Text(dc, "PrintPrep test page", 15 * k, 15 * k, 22, FontWeights.SemiBold);
            Text(dc, $"Printer: {printerName}", 15 * k, 25 * k, 11, FontWeights.Normal);
            Text(dc, DateTime.Now.ToString("f", CultureInfo.CurrentCulture), 15 * k, 31 * k, 11, FontWeights.Normal);
            Text(dc, "Frames: 5 mm (black) and 3 mm (grey) from the paper edge.", 15 * k, 37 * k, 11, FontWeights.Normal);

            // Colour bars: cyan, magenta, yellow, black, red, green, blue.
            Color[] colours =
            [
                Color.FromRgb(0, 174, 239), Color.FromRgb(236, 0, 140), Color.FromRgb(255, 242, 0),
                Colors.Black, Color.FromRgb(237, 28, 36), Color.FromRgb(0, 166, 81), Color.FromRgb(46, 49, 146),
            ];
            for (var i = 0; i < colours.Length; i++)
            {
                dc.DrawRectangle(new SolidColorBrush(colours[i]), null, new Rect((15 + i * 26) * k, 50 * k, 24 * k, 30 * k));
            }

            // Grey ramp in 10 % steps.
            for (var i = 0; i <= 10; i++)
            {
                var v = (byte)Math.Round(255 * (1 - i / 10.0));
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(v, v, v)), new Pen(Brushes.LightGray, 0.1 * k),
                    new Rect((15 + i * 16.5) * k, 90 * k, 16 * k, 16 * k));
                Text(dc, $"{i * 10}%", (16 + i * 16.5) * k, 108 * k, 8, FontWeights.Normal);
            }

            // Colour gradient strip.
            var stops = new GradientStopCollection
            {
                new GradientStop(Colors.Red, 0), new GradientStop(Colors.Yellow, 0.2), new GradientStop(Colors.Lime, 0.4),
                new GradientStop(Colors.Cyan, 0.6), new GradientStop(Colors.Blue, 0.8), new GradientStop(Colors.Magenta, 1),
            };
            var rainbow = new LinearGradientBrush(stops, new Point(0, 0), new Point(1, 0));
            dc.DrawRectangle(rainbow, null, new Rect(15 * k, 120 * k, 180 * k, 20 * k));

            // Ruler: 150 mm with marks every millimetre.
            var thin = new Pen(Brushes.Black, 0.15 * k);
            Text(dc, "150 mm ruler: measure it to check the driver isn't scaling the page.", 15 * k, 150 * k, 10, FontWeights.Normal);
            dc.DrawLine(thin, new Point(15 * k, 165 * k), new Point(165 * k, 165 * k));
            for (var mm = 0; mm <= 150; mm++)
            {
                var len = mm % 10 == 0 ? 6 : mm % 5 == 0 ? 4 : 2;
                dc.DrawLine(thin, new Point((15 + mm) * k, 165 * k), new Point((15 + mm) * k, (165 - len) * k));
                if (mm % 10 == 0) Text(dc, (mm / 10).ToString(CultureInfo.InvariantCulture), (14 + mm) * k, 166 * k, 7, FontWeights.Normal);
            }

            // Fine lines and small text, for sharpness.
            for (var i = 0; i < 20; i++)
            {
                dc.DrawLine(new Pen(Brushes.Black, (0.05 + i * 0.03) * k), new Point((15 + i * 9) * k, 180 * k), new Point((15 + i * 9) * k, 200 * k));
            }
            Text(dc, "Small text 6 pt: The quick brown fox jumps over the lazy dog 0123456789", 15 * k, 208 * k, 6, FontWeights.Normal);
            Text(dc, "Small text 8 pt: The quick brown fox jumps over the lazy dog 0123456789", 15 * k, 213 * k, 8, FontWeights.Normal);

            Text(dc, "If this page looks right, PrintPrep and the Canon driver are working together.", 15 * k, 270 * k, 11, FontWeights.Normal);
        }
        group.ClipGeometry = new RectangleGeometry(new Rect(size));
        group.Freeze();
        return group;
    }

    private static void Text(DrawingContext dc, string text, double x, double y, double points, FontWeight weight)
    {
        var ft = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, weight, FontStretches.Normal),
            points * 96 / 72,
            Brushes.Black,
            1.0);
        dc.DrawText(ft, new Point(x, y));
    }
}
