using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PrintPrep.App.Media;
using PrintPrep.App.Rendering;
using PrintPrep.Core;

namespace PrintPrep.App.Printing;

/// <summary>
/// Sends laid-out sheets to the Windows print system. The user picks the printer in the normal
/// Windows print dialog, whose Preferences button opens Canon's own driver settings; the job then
/// goes through that driver, so colour and paper handling are Canon's.
/// </summary>
public sealed class WindowsPrinter(MediaDecoder decoder)
{
    /// <summary>Print resolution for photos: the G2010's driver works at 300/600 dpi.</summary>
    public const int PrintDpi = 300;

    /// <summary>Names of the printers installed on this PC, default first.</summary>
    public static IReadOnlyList<string> InstalledPrinters()
    {
        try
        {
            using var server = new LocalPrintServer();
            var names = server.GetPrintQueues(new[] { EnumeratedPrintQueueTypes.Local, EnumeratedPrintQueueTypes.Connections })
                .Select(q => q.FullName)
                .ToList();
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

    /// <summary>The printer to open the dialog on: the saved one, else a Canon G2010, else the default.</summary>
    public static string? PreferredPrinter(string? saved)
    {
        var all = InstalledPrinters();
        if (saved != null && all.Contains(saved)) return saved;
        return all.FirstOrDefault(n => n.Contains("G2010", StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault(n => n.Contains("Canon", StringComparison.OrdinalIgnoreCase))
            ?? DefaultPrinterName();
    }

    private static PrintQueue? FindQueue(string? name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        try
        {
            var server = new LocalPrintServer();
            return server.GetPrintQueues(new[] { EnumeratedPrintQueueTypes.Local, EnumeratedPrintQueueTypes.Connections })
                .FirstOrDefault(q => q.FullName == name);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Shows the Windows print dialog on <paramref name="printerName"/>, preset from the job's settings.
    /// Returns null if the user cancelled. What they change in the dialog (or in Canon's Preferences) wins.
    /// </summary>
    public static PrintDialog? AskPrinter(string? printerName, PrintSettings s, bool landscape)
    {
        var dialog = new PrintDialog { UserPageRangeEnabled = false };
        var queue = FindQueue(printerName);
        if (queue != null) dialog.PrintQueue = queue;
        try
        {
            queue = dialog.PrintQueue;
        }
        catch (Exception)
        {
            // No printer installed: the dialog itself says so.
        }
        dialog.PrintTicket = TicketFor(queue, s, landscape);
        return dialog.ShowDialog() == true ? dialog : null;
    }

    /// <summary>
    /// A print ticket asking the driver for the job's paper, orientation, paper type, quality, colour and
    /// borderless printing. Drivers that don't understand a setting ignore it; the dialog shows the result.
    /// </summary>
    public static PrintTicket TicketFor(PrintQueue? queue, PrintSettings s, bool landscape)
    {
        PrintTicket ticket;
        try
        {
            ticket = queue?.UserPrintTicket?.Clone() ?? new PrintTicket();
        }
        catch (Exception)
        {
            ticket = new PrintTicket();
        }

        ticket.PageMediaSize = s.Paper == PaperSize.A4
            ? new PageMediaSize(PageMediaSizeName.ISOA4, 210 * SheetRenderer.DipPerMm, 297 * SheetRenderer.DipPerMm)
            : new PageMediaSize(PageMediaSizeName.NorthAmerica4x6, 4 * 96.0, 6 * 96.0);
        ticket.PageOrientation = landscape ? PageOrientation.Landscape : PageOrientation.Portrait;
        ticket.PageMediaType = s.PaperType switch
        {
            Core.PaperType.Glossy => PageMediaType.PhotographicGlossy,
            Core.PaperType.Matte => PageMediaType.PhotographicMatte,
            Core.PaperType.OtherPhoto => PageMediaType.Photographic,
            _ => PageMediaType.Plain,
        };
        ticket.OutputQuality = s.Quality switch
        {
            Core.Quality.InkSaver => OutputQuality.Draft,
            Core.Quality.High => OutputQuality.High,
            Core.Quality.Photo or Core.Quality.BestPhoto => OutputQuality.Photographic,
            _ => OutputQuality.Normal,
        };
        ticket.OutputColor = s.Color switch
        {
            ColorMode.Color => OutputColor.Color,
            ColorMode.Grayscale => OutputColor.Grayscale,
            _ => OutputColor.Monochrome,
        };
        ticket.PageBorderless = s.MarginMm <= 0 ? PageBorderless.Borderless : PageBorderless.None;
        // Copies and two-sided are laid out by PrintPrep itself (collation and the G2010's manual flip).
        ticket.CopyCount = 1;
        ticket.Duplexing = Duplexing.OneSided;

        if (queue == null) return ticket;
        try
        {
            return queue.MergeAndValidatePrintTicket(queue.UserPrintTicket, ticket).ValidatedPrintTicket;
        }
        catch (Exception)
        {
            return ticket;
        }
    }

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

    /// <summary>Sends a document to the printer chosen in <paramref name="dialog"/>.</summary>
    public static void Send(PrintDialog dialog, FixedDocument doc, string jobName) =>
        dialog.PrintDocument(doc.DocumentPaginator, jobName);
}
