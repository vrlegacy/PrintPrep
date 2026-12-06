using System.Globalization;
using System.Text.Json.Serialization;

namespace PrintPrep.Core;

// The same print options as the Android app (app/src/main/java/io/printprep/app/model/Model.kt),
// so a job looks the same whichever device lays it out. Sizes are in millimetres.

/// <summary>Paper sizes the app can lay out on. Sizes are portrait.</summary>
public enum PaperSize { A4, Photo4x6 }

public enum PaperType { Plain, Glossy, Matte, OtherPhoto }

/// <summary>Print quality, passed to the Windows driver as the print ticket's output quality.</summary>
public enum Quality { InkSaver, Standard, High, Photo, BestPhoto }

public enum ColorMode { Color, Grayscale, BlackOnly, BwDocument }

public enum FitMode { Fit, Fill }

/// <summary>Named PaperOrientation (not PageOrientation) so it doesn't clash with System.Printing.</summary>
public enum PaperOrientation { Auto, Portrait, Landscape }

public enum MarginPreset { Default, Minimum, None, Custom }

public enum Duplex { Off, LongEdge, ShortEdge }

public enum PageSet { All, Odd, Even, Custom }

public enum ItemKind { Image, PdfPage }

public static class Labels
{
    public static string Label(this PaperSize p) => p switch
    {
        PaperSize.A4 => "A4",
        _ => "4×6 in (10×15 cm)",
    };

    public static double WidthMm(this PaperSize p) => p == PaperSize.A4 ? 210 : 101.6;
    public static double HeightMm(this PaperSize p) => p == PaperSize.A4 ? 297 : 152.4;

    public static string Label(this PaperType t) => t switch
    {
        PaperType.Plain => "Plain",
        PaperType.Glossy => "Glossy photo",
        PaperType.Matte => "Matte photo",
        _ => "Other photo",
    };

    public static string Label(this Quality q) => q switch
    {
        Quality.InkSaver => "Ink saver",
        Quality.Standard => "Standard",
        Quality.High => "High",
        Quality.Photo => "Photo",
        _ => "Best photo",
    };

    public static string InkHint(this Quality q) => q switch
    {
        Quality.InkSaver => "Low",
        Quality.Standard => "Normal",
        Quality.BestPhoto => "Highest",
        _ => "High",
    };

    public static string Label(this ColorMode c) => c switch
    {
        ColorMode.Color => "Colour",
        ColorMode.Grayscale => "Black and white",
        ColorMode.BlackOnly => "Black ink only",
        _ => "B&W document",
    };

    public static string Label(this FitMode f) => f == FitMode.Fit ? "Fit to frame" : "Fill frame (crop)";

    public static string Label(this PaperOrientation o) => o switch
    {
        PaperOrientation.Auto => "Auto",
        PaperOrientation.Portrait => "Portrait",
        _ => "Landscape",
    };

    public static string Label(this MarginPreset m) => m switch
    {
        MarginPreset.Default => "Default (5 mm)",
        MarginPreset.Minimum => "Minimum (3 mm)",
        MarginPreset.None => "None (borderless)",
        _ => "Custom",
    };

    public static double Mm(this MarginPreset m) => m switch
    {
        MarginPreset.Minimum => 3,
        MarginPreset.None => 0,
        _ => 5,
    };

    public static string Label(this Duplex d) => d switch
    {
        Duplex.Off => "Off",
        Duplex.LongEdge => "Manual – flip on long edge",
        _ => "Manual – flip on short edge",
    };

    public static string Label(this PageSet p) => p switch
    {
        PageSet.All => "All",
        PageSet.Odd => "Odd only",
        PageSet.Even => "Even only",
        _ => "Custom",
    };
}

/// <summary>How items are arranged on a sheet.</summary>
public abstract record LayoutPreset(string Label);

/// <summary>A grid. <see cref="Cols"/> × <see cref="Rows"/> are for a portrait sheet; landscape swaps them.</summary>
public sealed record GridPreset(int PerSheet, int Cols, int Rows)
    : LayoutPreset(PerSheet.ToString(CultureInfo.InvariantCulture));

/// <summary>
/// Fixed-size cells (e.g. passport photos), as many as fit on the sheet. Choosing one also sets the page
/// margin to <see cref="MarginMm"/> and the space between photos to <see cref="GapMm"/> (see
/// <see cref="PrintSettings.WithLayout"/>).
/// </summary>
public sealed record FixedSizePreset(string Name, double CellWidthMm, double CellHeightMm, double MarginMm = 3, double GapMm = 3)
    : LayoutPreset(Name);

public static class Presets
{
    public static readonly IReadOnlyList<LayoutPreset> All =
    [
        new GridPreset(1, 1, 1),
        new GridPreset(2, 1, 2),
        new GridPreset(4, 2, 2),
        new GridPreset(6, 2, 3),
        new GridPreset(8, 2, 4),
        new GridPreset(9, 3, 3),
        new GridPreset(12, 3, 4),
        new GridPreset(16, 4, 4),
        new GridPreset(20, 4, 5),
        new GridPreset(32, 4, 8),
        // 32 × 36 mm with 2 mm between: 6 across an A4 sheet inside the 3 mm margin (6 × 32 + 5 × 2 = 202 of 204 mm).
        new FixedSizePreset("Passport 32×36 mm", 32, 36, MarginMm: 3, GapMm: 2),
        new FixedSizePreset("Stamp 25×30 mm", 25, 30, MarginMm: 3, GapMm: 3),
    ];

    public static LayoutPreset Single => All[0];

    /// <summary>The preset with this label; the passport preset under its earlier name; else one per sheet.</summary>
    public static LayoutPreset Find(string? label) =>
        All.FirstOrDefault(p => p.Label == label)
        ?? (label != null && label.StartsWith("Passport", StringComparison.Ordinal) ? All.First(p => p.Label.StartsWith("Passport", StringComparison.Ordinal)) : null)
        ?? Single;
}

/// <summary>Every print option. Immutable: change it with <c>s with { ... }</c>.</summary>
public sealed record PrintSettings
{
    // Layout
    [JsonIgnore] public LayoutPreset Layout { get; init; } = Presets.Single;

    /// <summary>The layout by its label, for the settings file.</summary>
    public string LayoutName
    {
        get => Layout.Label;
        init => Layout = Presets.Find(value);
    }

    public PaperOrientation Orientation { get; init; } = PaperOrientation.Auto;
    public bool RepeatToFill { get; init; }
    public double GapMm { get; init; } = 3;
    public bool Border { get; init; }
    public bool CutLines { get; init; }

    // Fit
    public FitMode Fit { get; init; } = FitMode.Fit;
    public bool AutoRotate { get; init; } = true;
    public int ScalePercent { get; init; } = 100;
    public MarginPreset Margin { get; init; } = MarginPreset.None;
    public double CustomMarginMm { get; init; } = 5;

    // Paper & quality
    public PaperSize Paper { get; init; } = PaperSize.A4;
    public PaperType PaperType { get; init; } = PaperType.Plain;
    public Quality Quality { get; init; } = Quality.Standard;
    /// <summary>
    /// The exact Media Type picked from the printer driver's own list (its display name), or null to
    /// use the driver's closest match for <see cref="PaperType"/>.
    /// </summary>
    public string? DriverMediaType { get; init; }

    // Colour
    public ColorMode Color { get; init; } = ColorMode.Color;
    /// <summary>-0.5 .. 0.5</summary>
    public double Brightness { get; init; }
    /// <summary>0.5 .. 2</summary>
    public double Contrast { get; init; } = 1;

    // Pages
    public PageSet PageSet { get; init; } = PageSet.All;
    public string PageRange { get; init; } = "";
    public int Copies { get; init; } = 1;
    public bool Collate { get; init; } = true;
    /// <summary>The G2010 stacks pages face up, so printing the last page first leaves page 1 on top.</summary>
    public bool LastPageFirst { get; init; } = true;
    public Duplex Duplex { get; init; } = Duplex.Off;
    public bool ReverseBackOrder { get; init; }
    public bool RotateBack180 { get; init; }

    [JsonIgnore] public double MarginMm => Margin == MarginPreset.Custom ? CustomMarginMm : Margin.Mm();

    /// <summary>Colour mode with print quality following it: Ink saver for grayscale, Standard (or Photo on photo paper) for colour.</summary>
    public PrintSettings WithColor(ColorMode c) => this with
    {
        Color = c,
        Quality = c != ColorMode.Color ? Quality.InkSaver
            : PaperType != PaperType.Plain ? Quality.Photo
            : Quality.Standard,
    };

    /// <summary>Paper type with quality following it, as on Android: photo paper gets at least Photo, plain at most High.</summary>
    public PrintSettings WithPaperType(PaperType t) => this with
    {
        PaperType = t,
        DriverMediaType = null,
        Quality = t != PaperType.Plain && Quality < Quality.Photo ? Quality.Photo
            : t == PaperType.Plain && Quality >= Quality.Photo ? Quality.Standard
            : Quality,
    };

    /// <summary>An exact driver Media Type; <paramref name="kind"/> is what kind of paper it is.</summary>
    public PrintSettings WithDriverMediaType(string name, PaperType kind) => WithPaperType(kind) with { DriverMediaType = name };

    /// <summary>Layout, switching to Fill for fixed-size cells (passport photos should fill their frame).</summary>
    /// <summary>
    /// Switches layout. A fixed-size preset (passport, stamp) also fills its cells and takes the preset's page
    /// margin and spacing; a margin is also what keeps the printer from printing borderless, which would
    /// enlarge the page slightly and so the photos.
    /// </summary>
    public PrintSettings WithLayout(LayoutPreset preset)
    {
        if (preset is not FixedSizePreset f) return this with { Layout = preset };
        MarginPreset? named = Enum.GetValues<MarginPreset>()
            .Where(m => m != MarginPreset.Custom && Math.Abs(m.Mm() - f.MarginMm) < 0.001)
            .Select(m => (MarginPreset?)m).FirstOrDefault();
        return this with
        {
            Layout = preset,
            Fit = FitMode.Fill,
            Margin = named ?? MarginPreset.Custom,
            CustomMarginMm = named == null ? f.MarginMm : CustomMarginMm,
            GapMm = f.GapMm,
        };
    }
}

/// <summary>
/// Per-item edits. Offsets are fractions of the cell size.
/// The crop rectangle is in the upright image's own coordinates (0..1, before rotation).
/// </summary>
public sealed record ItemEdit
{
    public int Rotation { get; init; }
    public bool Flip { get; init; }
    public double Zoom { get; init; } = 1;
    public double OffsetX { get; init; }
    public double OffsetY { get; init; }
    public int Copies { get; init; } = 1;
    public double CropLeft { get; init; }
    public double CropTop { get; init; }
    public double CropRight { get; init; } = 1;
    public double CropBottom { get; init; } = 1;
    /// <summary>Free rotation by hand, in degrees, on top of the 90° steps in <see cref="Rotation"/>.</summary>
    public double Angle { get; init; }
    /// <summary>True once the user picked a rotation: auto-rotate then leaves this item alone.</summary>
    public bool ManualRotation { get; init; }

    public double CropWidth => Math.Clamp(CropRight - CropLeft, 0.02, 1);
    public double CropHeight => Math.Clamp(CropBottom - CropTop, 0.02, 1);
}

/// <summary>
/// One printable thing: a photo or one PDF page. <see cref="Source"/> is the key of its original in an
/// <see cref="Storage.IMediaStore"/>; <see cref="WidthPx"/> × <see cref="HeightPx"/> is its upright size
/// (only the ratio matters for layout).
/// </summary>
public sealed record JobItem(
    long Id,
    string Source,
    ItemKind Kind,
    int PageIndex,
    int WidthPx,
    int HeightPx,
    string Name)
{
    public ItemEdit Edit { get; init; } = new();
}
