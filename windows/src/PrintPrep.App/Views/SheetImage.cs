using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using PrintPrep.App.Rendering;
using PrintPrep.Core;

namespace PrintPrep.App.Views;

/// <summary>
/// One sheet drawn on a white page with a shadow, for the previews. Loading runs in the background;
/// a newer request replaces an older one still loading.
/// </summary>
public sealed class SheetImage : Border
{
    private readonly Image image = new() { Stretch = Stretch.Fill };
    private int version;

    public SheetImage()
    {
        Background = Brushes.White;
        Child = image;
        Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Opacity = 0.25, Color = Colors.Black };
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
    }

    public void Clear()
    {
        version++;
        image.Source = null;
    }

    /// <summary>Draws <paramref name="sheet"/> with photos loaded for <paramref name="dpi"/>.</summary>
    public async Task ShowAsync(AppState state, Sheet sheet, PrintSettings s, int dpi)
    {
        var v = ++version;
        var bitmaps = await state.Decoder.PrepareAsync(sheet, s, dpi);
        if (v != version) return;
        var drawing = new DrawingImage(SheetRenderer.Draw(sheet, s, bitmaps));
        drawing.Freeze();
        image.Source = drawing;
    }
}
