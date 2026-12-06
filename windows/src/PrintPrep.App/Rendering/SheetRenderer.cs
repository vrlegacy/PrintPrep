using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PrintPrep.Core;

namespace PrintPrep.App.Rendering;

/// <summary>
/// Draws one sheet as a WPF drawing, in device-independent units (1/96 inch). The same drawing is
/// shown in the preview and sent to the printer, so what you see is what prints. Ported from the
/// Android app's SheetRenderer.kt.
/// </summary>
public static class SheetRenderer
{
    public const double DipPerMm = 96.0 / 25.4;

    public static Size PageSize(Sheet sheet) => new(sheet.PaperW * DipPerMm, sheet.PaperH * DipPerMm);

    /// <summary>
    /// The drawing for <paramref name="sheet"/>. <paramref name="bitmaps"/> maps item ids to their
    /// loaded, colour-filtered pixels (see <c>MediaDecoder.PrepareAsync</c>); items without one are left blank.
    /// </summary>
    public static DrawingGroup Draw(Sheet sheet, PrintSettings s, IReadOnlyDictionary<long, BitmapSource> bitmaps)
    {
        var size = PageSize(sheet);
        var page = new Rect(size);
        var group = new DrawingGroup();
        using (var dc = group.Open())
        {
            dc.DrawRectangle(Brushes.White, null, page);
            var border = BorderPen(new SolidColorBrush(Color.FromRgb(90, 90, 90)), dashed: false);
            foreach (var p in sheet.Placements)
            {
                var cell = ToDip(p.Cell);
                if (bitmaps.TryGetValue(p.Item.Id, out var bmp))
                {
                    DrawItem(dc, bmp, cell, p.Item.Edit, s.Fit, s.ScalePercent, p.Rotation);
                }
                if (s.Border) dc.DrawRectangle(null, border, cell);
            }
            if (s.CutLines)
            {
                var dash = BorderPen(new SolidColorBrush(Color.FromRgb(170, 170, 170)), dashed: true);
                foreach (var p in sheet.Placements) dc.DrawRectangle(null, dash, ToDip(p.Cell));
            }
        }
        // Keeps the drawing exactly the page size, even where a line sits on the paper's edge.
        group.ClipGeometry = new RectangleGeometry(page);
        group.Freeze();
        return group;
    }

    /// <summary>Draws a bitmap into a cell with fit/fill, user zoom/pan, rotation and flip; clipped to the cell.</summary>
    public static void DrawItem(DrawingContext dc, BitmapSource bmp, Rect cell, ItemEdit edit, FitMode fit, int scalePercent, int rotation)
    {
        int bw = bmp.PixelWidth, bh = bmp.PixelHeight;
        if (bw <= 0 || bh <= 0 || cell.Width <= 0 || cell.Height <= 0) return;

        var left = Math.Clamp((int)(edit.CropLeft * bw), 0, bw - 1);
        var top = Math.Clamp((int)(edit.CropTop * bh), 0, bh - 1);
        var right = Math.Clamp((int)(edit.CropRight * bw), left + 1, bw);
        var bottom = Math.Clamp((int)(edit.CropBottom * bh), top + 1, bh);
        BitmapSource src = bmp;
        if (left > 0 || top > 0 || right < bw || bottom < bh)
        {
            var cropped = new CroppedBitmap(bmp, new Int32Rect(left, top, right - left, bottom - top));
            cropped.Freeze();
            src = cropped;
        }

        double w = right - left, h = bottom - top;
        var (rw, rh) = rotation % 180 != 0 ? (h, w) : (w, h);
        var fitScale = fit == FitMode.Fit
            ? Math.Min(cell.Width / rw, cell.Height / rh)
            : Math.Max(cell.Width / rw, cell.Height / rh);
        var k = fitScale * edit.Zoom * (scalePercent / 100.0);

        var pushes = 0;
        dc.PushClip(new RectangleGeometry(cell)); pushes++;
        dc.PushTransform(new TranslateTransform(
            cell.X + cell.Width / 2 + edit.OffsetX * cell.Width,
            cell.Y + cell.Height / 2 + edit.OffsetY * cell.Height)); pushes++;
        dc.PushTransform(new RotateTransform(rotation + edit.Angle)); pushes++;
        if (edit.Flip)
        {
            dc.PushTransform(new ScaleTransform(-1, 1));
            pushes++;
        }
        dc.DrawImage(src, new Rect(-w * k / 2, -h * k / 2, w * k, h * k));
        for (var i = 0; i < pushes; i++) dc.Pop();
    }

    /// <summary>
    /// Image pixels to load for one placement at <paramref name="dpi"/>: enough for the cell, plus
    /// headroom for zoom, crop, fill and scale. Same rule as Android's neededPixels.
    /// </summary>
    public static int NeededPixels(Placement p, PrintSettings s, int dpi)
    {
        var longMm = Math.Max(p.Cell.Width, p.Cell.Height);
        var extra = Math.Max(1, p.Item.Edit.Zoom) / Math.Min(p.Item.Edit.CropWidth, p.Item.Edit.CropHeight) *
            (s.Fit == FitMode.Fill ? 1.5 : 1) *
            Math.Max(1, s.ScalePercent / 100.0);
        return Math.Clamp((int)Math.Ceiling(longMm / 25.4 * dpi * extra), 64, 4000);
    }

    private static Pen BorderPen(Brush brush, bool dashed)
    {
        var pen = new Pen(brush, Math.Max(0.5, 0.2 * DipPerMm));
        if (dashed)
        {
            // Dash lengths are in multiples of the pen width: 2 mm on, 1.5 mm off.
            var unit = pen.Thickness;
            pen.DashStyle = new DashStyle([2 * DipPerMm / unit, 1.5 * DipPerMm / unit], 0);
        }
        pen.Freeze();
        return pen;
    }

    private static Rect ToDip(MmRect r) => new(r.Left * DipPerMm, r.Top * DipPerMm, r.Width * DipPerMm, r.Height * DipPerMm);
}
