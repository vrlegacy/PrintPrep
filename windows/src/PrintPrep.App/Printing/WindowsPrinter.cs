using System.IO;
using System.Printing;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using PrintPrep.App.Media;
using PrintPrep.App.Rendering;
using PrintPrep.Core;
using PrintPrep.Core.Driver;

namespace PrintPrep.App.Printing;

/// <summary>
/// Talks to the installed printer driver (Canon's own G2010 driver) through the Windows print system:
/// reads what the driver offers, builds print tickets in the driver's own terms, and sends pages
/// straight to it. No Windows print dialog is involved.
/// </summary>
public sealed class WindowsPrinter(MediaDecoder decoder)
{
    /// <summary>Print resolution for photos: the G2010's driver works at 300/600 dpi.</summary>
    public const int PrintDpi = 300;

    private static readonly EnumeratedPrintQueueTypes[] QueueTypes =
        [EnumeratedPrintQueueTypes.Local, EnumeratedPrintQueueTypes.Connections];

    /// <summary>Names of the printers installed on this PC, default first.</summary>
    public static IReadOnlyList<string> InstalledPrinters()
    {
        try
        {
            using var server = new LocalPrintServer();
            var names = server.GetPrintQueues(QueueTypes).Select(q => q.FullName).ToList();
            var def = DefaultPrinterName();
            if (def != null && names.Remove(def)) names.Insert(0, def);
            return names;
        }
        catch (Exception)
        {
            return [];
        }
    }

    public static string? DefaultPrinterName()
    {
        try
        {
            return LocalPrintServer.GetDefaultPrintQueue().FullName;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>The printer to use: the saved one, else a Canon G2010, else any Canon, else the Windows default.</summary>
    public static string? PreferredPrinter(string? saved)
    {
        var all = InstalledPrinters();
        if (saved != null && all.Contains(saved)) return saved;
        return all.FirstOrDefault(n => n.Contains("G2010", StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault(n => n.Contains("Canon", StringComparison.OrdinalIgnoreCase))
            ?? DefaultPrinterName();
    }

    public static PrintQueue? FindQueue(string? name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        try
        {
            var server = new LocalPrintServer();
            return server.GetPrintQueues(QueueTypes).FirstOrDefault(q => q.FullName == name);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>The driver's options (media types, qualities, …) as the driver itself lists them.</summary>
    public static DriverCapabilities? LoadCapabilities(PrintQueue queue)
    {
        try
        {
            using var xml = queue.GetPrintCapabilitiesAsXml();
            return DriverCapabilities.Parse(xml);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static string DriverName(PrintQueue queue)
    {
        try
        {
            return queue.QueueDriver.Name;
        }
        catch (Exception)
        {
            return "unknown driver";
        }
    }

    public static string TicketXml(PrintTicket ticket)
    {
        using var stream = ticket.GetXmlStream();
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// The printer's current Printing Preferences with the job's settings put in, in the driver's own
    /// options (e.g. Canon's "Photo Paper Plus Glossy II"). Everything PrintPrep doesn't set stays as it
    /// is in the driver. Copies stay at 1: PrintPrep lays copies out itself.
    /// </summary>
    public static PrintTicket BuildTicket(PrintQueue queue, DriverCapabilities? caps, PrintSettings s, bool landscape)
    {
        PrintTicket baseTicket;
        try
        {
            baseTicket = queue.UserPrintTicket ?? queue.DefaultPrintTicket ?? new PrintTicket();
        }
        catch (Exception)
        {
            baseTicket = new PrintTicket();
        }

        var delta = caps != null ? DriverTicket(caps, s, landscape) : PublicTicket(s, landscape);
        delta.CopyCount = 1;
        try
        {
            return queue.MergeAndValidatePrintTicket(baseTicket, delta).ValidatedPrintTicket;
        }
        catch (Exception)
        {
            return delta;
        }
    }

    private static PrintTicket DriverTicket(DriverCapabilities caps, PrintSettings s, bool landscape)
    {
        var xml = caps.DeltaTicketXml(caps.Choose(s, landscape).All);
        return new PrintTicket(new MemoryStream(Encoding.UTF8.GetBytes(xml)));
    }

    /// <summary>For a driver whose capabilities can't be read: the standard Print Schema values.</summary>
    private static PrintTicket PublicTicket(PrintSettings s, bool landscape) => new()
    {
        PageMediaSize = s.Paper == PaperSize.A4
            ? new PageMediaSize(PageMediaSizeName.ISOA4, 210 * SheetRenderer.DipPerMm, 297 * SheetRenderer.DipPerMm)
            : new PageMediaSize(PageMediaSizeName.NorthAmerica4x6, 4 * 96.0, 6 * 96.0),
        PageOrientation = landscape ? PageOrientation.Landscape : PageOrientation.Portrait,
        PageMediaType = s.PaperType switch
        {
            Core.PaperType.Glossy => PageMediaType.PhotographicGlossy,
            Core.PaperType.Matte => PageMediaType.PhotographicMatte,
            Core.PaperType.OtherPhoto => PageMediaType.Photographic,
            _ => PageMediaType.Plain,
        },
        OutputQuality = s.Quality switch
        {
            Core.Quality.InkSaver => OutputQuality.Draft,
            Core.Quality.High => OutputQuality.High,
            Core.Quality.Photo or Core.Quality.BestPhoto => OutputQuality.Photographic,
            _ => OutputQuality.Normal,
        },
        OutputColor = s.Color switch
        {
            ColorMode.Color => OutputColor.Color,
            ColorMode.Grayscale => OutputColor.Grayscale,
            _ => OutputColor.Monochrome,
        },
        PageBorderless = s.MarginMm <= 0 ? PageBorderless.Borderless : PageBorderless.None,
    };

    /// <summary>
    /// Loads every photo at print resolution and builds the pages. A <see cref="TwoSidedPlan.BlankBack"/>
    /// entry (sheet number 0) becomes a blank page, so that sheet just feeds through.
    /// </summary>
    public async Task<FixedDocument> BuildDocumentAsync(
        IReadOnlyList<Sheet> sheets, PrintSettings s, bool rotate180, Size blankSize, IProgress<string>? progress = null)
    {
        var pages = new List<(DrawingGroup? Drawing, Size Size)>();
        for (var i = 0; i < sheets.Count; i++)
        {
            progress?.Report($"Preparing page {i + 1} of {sheets.Count}…");
            var sheet = sheets[i];
            if (sheet.Number == TwoSidedPlan.BlankBack)
            {
                pages.Add((null, blankSize));
                continue;
            }
            var bitmaps = await decoder.PrepareAsync(sheet, s, PrintDpi, useCache: false);
            pages.Add((SheetRenderer.Draw(sheet, s, bitmaps), SheetRenderer.PageSize(sheet)));
        }

        var doc = new FixedDocument();
        if (pages.Count > 0) doc.DocumentPaginator.PageSize = pages[0].Size;
        foreach (var (drawing, size) in pages) doc.Pages.Add(PageOf(drawing, size, rotate180));
        return doc;
    }

    /// <summary>One printed page holding a drawing, optionally turned 180° (backs of short-edge flips).</summary>
    public static PageContent PageOf(Drawing? drawing, Size size, bool rotate180)
    {
        var page = new FixedPage { Width = size.Width, Height = size.Height, Background = Brushes.White };
        if (drawing != null)
        {
            var image = new Image
            {
                Source = new DrawingImage(drawing),
                Width = size.Width,
                Height = size.Height,
                Stretch = Stretch.Fill,
            };
            if (rotate180)
            {
                image.RenderTransformOrigin = new Point(0.5, 0.5);
                image.RenderTransform = new RotateTransform(180);
            }
            page.Children.Add(image);
        }
        page.Measure(size);
        page.Arrange(new Rect(size));
        page.UpdateLayout();
        return new PageContent { Child = page };
    }

    /// <summary>Sends a document straight to the printer's driver with <paramref name="ticket"/>.</summary>
    public static void Send(PrintQueue queue, PrintTicket ticket, FixedDocument doc, string jobName)
    {
        try
        {
            queue.CurrentJobSettings.Description = jobName;
        }
        catch (Exception)
        {
            // The job name is only cosmetic.
        }
        var writer = PrintQueue.CreateXpsDocumentWriter(queue);
        writer.Write(doc.DocumentPaginator, ticket);
    }
}
