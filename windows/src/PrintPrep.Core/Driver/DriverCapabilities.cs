using System.Xml.Linq;

namespace PrintPrep.Core.Driver;

/// <summary>One choice in one of the printer driver's settings, e.g. Media Type = "Photo Paper Plus Glossy II".</summary>
public sealed record DriverOption(XName Feature, string FeatureName, XName Key, string DisplayName, XElement Element)
{
    /// <summary>Display name and keyword, lower case, for matching.</summary>
    public string Text { get; } = (DisplayName + " " + Key.LocalName).ToLowerInvariant();
}

/// <summary>The driver options PrintPrep sets for a job, one per driver setting (null where the driver has none).</summary>
public sealed record DriverChoice(
    DriverOption? MediaType,
    DriverOption? Quality,
    DriverOption? Color,
    DriverOption? Borderless,
    DriverOption? MediaSize,
    DriverOption? Orientation)
{
    public IEnumerable<DriverOption> All =>
        new[] { MediaType, Quality, Color, Borderless, MediaSize, Orientation }.OfType<DriverOption>();

    /// <summary>A short key for "has anything changed?".</summary>
    public string Signature => string.Join("|", All.Select(o => o.Key.ToString()));
}

/// <summary>
/// What a printer driver (here Canon's own G2010 driver) offers, read from its Print Schema
/// capabilities document, and the mapping between PrintPrep's settings and the driver's own options.
/// This is plain XML work with no Windows APIs, so it can be tested anywhere; the app reads the
/// documents from Windows and hands them over.
/// </summary>
public sealed class DriverCapabilities
{
    public static readonly XNamespace Psf = "http://schemas.microsoft.com/windows/2003/08/printing/printschemaframework";
    public static readonly XNamespace Psk = "http://schemas.microsoft.com/windows/2003/08/printing/printschemakeywords";

    public static readonly XName MediaType = Psk + "PageMediaType";
    public static readonly XName Quality = Psk + "PageOutputQuality";
    public static readonly XName Color = Psk + "PageOutputColor";
    public static readonly XName Borderless = Psk + "PageBorderless";
    public static readonly XName MediaSize = Psk + "PageMediaSize";
    public static readonly XName Orientation = Psk + "PageOrientation";

    private static readonly XName[] Mapped = [MediaType, Quality, Color, Borderless, MediaSize, Orientation];

    private readonly List<XAttribute> namespaces;
    private readonly Dictionary<XName, List<DriverOption>> features = new();

    private DriverCapabilities(XElement root)
    {
        // Option names like "ns0000:PlainPaper" use prefixes declared in this document; a ticket that names
        // these options needs the same declarations.
        namespaces = root.DescendantsAndSelf().Attributes()
            .Where(a => a.IsNamespaceDeclaration)
            .GroupBy(a => a.Name)
            .Select(g => new XAttribute(g.First()))
            .ToList();

        foreach (var feature in root.Elements(Psf + "Feature"))
        {
            var featureName = (string?)feature.Attribute("name");
            if (featureName == null) continue;
            var key = Resolve(feature, featureName);
            var options = new List<DriverOption>();
            foreach (var option in feature.Elements(Psf + "Option"))
            {
                var name = (string?)option.Attribute("name");
                // Options without a name, or with values the user types in (custom sizes), can't be picked from a list.
                if (name == null || option.Descendants(Psf + "ParameterRef").Any()) continue;
                var optionKey = Resolve(option, name);
                options.Add(new DriverOption(key, featureName, optionKey, DisplayName(option) ?? optionKey.LocalName, option));
            }
            features[key] = options;
        }
    }

    public static DriverCapabilities Parse(Stream xml) => new(XDocument.Load(xml).Root ?? throw new FormatException("Empty capabilities"));

    public static DriverCapabilities Parse(string xml) => new(XDocument.Parse(xml).Root ?? throw new FormatException("Empty capabilities"));

    public IReadOnlyList<DriverOption> Options(XName feature) =>
        features.TryGetValue(feature, out var list) ? list : [];

    // ------------------------------------------------------------------ app → driver

    /// <summary>The driver's options that best match the job's settings.</summary>
    public DriverChoice Choose(PrintSettings s, bool landscape) => new(
        ChooseMediaType(s),
        ChooseQuality(s.Quality),
        ChooseColor(s.Color),
        ChooseBorderless(s.MarginMm <= 0),
        ChooseSize(s.Paper),
        First(Options(Orientation), KeyIs(landscape ? "Landscape" : "Portrait")));

    private DriverOption? ChooseMediaType(PrintSettings s)
    {
        var opts = Options(MediaType);
        if (s.DriverMediaType is { } exact && opts.FirstOrDefault(o => o.DisplayName == exact) is { } picked) return picked;
        return s.PaperType switch
        {
            PaperType.Plain => First(opts, KeyIs("Plain"), Says("plain")),
            PaperType.Glossy => First(opts, Says("plus glossy"), o => o.Text.Contains("glossy") && !o.Text.Contains("semi"),
                KeyIs("PhotographicGlossy"), KeyIs("PhotographicHighGloss"), Says("gloss")),
            PaperType.Matte => First(opts, Says("matte"), KeyIs("PhotographicMatte")),
            _ => First(opts, Says("luster"), Says("semi"), KeyIs("PhotographicSemiGloss"), KeyIs("PhotographicSatin"),
                KeyIs("Photographic"), Says("photo")),
        };
    }

    private DriverOption? ChooseQuality(Quality q)
    {
        var opts = Options(Quality);
        return q switch
        {
            Core.Quality.InkSaver => First(opts, KeyIs("Draft"), Says("draft"), Says("fast"), KeyIs("Normal"), Says("standard")),
            Core.Quality.Standard => First(opts, KeyIs("Normal"), Says("standard"), Says("normal")),
            Core.Quality.High => First(opts, KeyIs("High"), Says("high"), KeyIs("Normal")),
            Core.Quality.Photo => First(opts, KeyIs("Photographic"), KeyIs("High"), Says("high")),
            _ => First(opts, Says("highest"), Says("best"), KeyIs("Photographic"), KeyIs("High"), Says("high")),
        };
    }

    private DriverOption? ChooseColor(ColorMode c)
    {
        var opts = Options(Color);
        return c switch
        {
            ColorMode.Color => First(opts, KeyIs("Color"), Says("colo")),
            ColorMode.BlackOnly => First(opts, KeyIs("Monochrome"), Says("mono"), KeyIs("Grayscale"), Says("gray"), Says("grey")),
            _ => First(opts, KeyIs("Grayscale"), Says("gray"), Says("grey"), KeyIs("Monochrome")),
        };
    }

    private DriverOption? ChooseBorderless(bool borderless)
    {
        var opts = Options(Borderless);
        return borderless
            ? First(opts, KeyIs("Borderless"), Says("borderless"))
            : First(opts, KeyIs("None"), o => !o.Text.Contains("borderless"));
    }

    private DriverOption? ChooseSize(PaperSize p)
    {
        var opts = Options(MediaSize);
        return p == PaperSize.A4
            ? First(opts, KeyIs("ISOA4"), SizeIs(210000, 297000))
            : First(opts, KeyIs("NorthAmerica4x6"), SizeIs(101600, 152400));
    }

    /// <summary>
    /// A Print Schema ticket holding only <paramref name="options"/>. Windows merges it onto the
    /// printer's own settings, so everything PrintPrep doesn't set stays as the user left it in the driver.
    /// </summary>
    public string DeltaTicketXml(IEnumerable<DriverOption> options)
    {
        var ticket = new XElement(Psf + "PrintTicket", new XAttribute("version", "1"));
        foreach (var ns in namespaces) ticket.Add(new XAttribute(ns));
        foreach (var o in options)
        {
            // A ticket's Option may carry only "name": capabilities add others (e.g. constrained="psk:None")
            // that Windows rejects in a ticket as "not well-formed".
            var option = new XElement(o.Element.Name,
                new XAttribute("name", (string)o.Element.Attribute("name")!),
                o.Element.Elements(Psf + "ScoredProperty").Select(TicketCopy));
            ticket.Add(new XElement(Psf + "Feature", new XAttribute("name", o.FeatureName), option));
        }
        return new XDocument(new XDeclaration("1.0", "UTF-8", null), ticket).ToString();
    }

    /// <summary>
    /// Copies a capabilities element into ticket form: Value elements keep their attributes (xsi:type),
    /// every other element keeps only its name.
    /// </summary>
    private static XElement TicketCopy(XElement e) => e.Name == Psf + "Value"
        ? new XElement(e)
        : new XElement(e.Name,
            e.Attribute("name") is { } name ? new XAttribute("name", name.Value) : null,
            e.Elements().Select(TicketCopy));

    // ------------------------------------------------------------------ driver → app

    /// <summary>The option selected for each mapped setting in a print ticket (the printer's preferences or a job).</summary>
    public Dictionary<XName, DriverOption> Selected(string ticketXml)
    {
        var result = new Dictionary<XName, DriverOption>();
        var root = XDocument.Parse(ticketXml).Root;
        if (root == null) return result;
        foreach (var feature in root.Descendants(Psf + "Feature"))
        {
            var featureName = (string?)feature.Attribute("name");
            if (featureName == null) continue;
            var key = Resolve(feature, featureName);
            if (!Mapped.Contains(key) || result.ContainsKey(key)) continue;
            var option = feature.Element(Psf + "Option");
            var name = (string?)option?.Attribute("name");
            if (option == null || name == null) continue;
            var optionKey = Resolve(option, name);
            result[key] = Options(key).FirstOrDefault(o => o.Key == optionKey)
                ?? new DriverOption(key, featureName, optionKey, DisplayName(option) ?? optionKey.LocalName, option);
        }
        return result;
    }

    /// <summary>
    /// The settings after taking what the driver has selected in <paramref name="ticketXml"/>. A setting
    /// changes only where the driver's option differs from the one PrintPrep would choose, so values the
    /// driver can't tell apart (e.g. Photo and Best photo on a driver with one photo quality) are kept.
    /// Orientation is taken only when <paramref name="takeOrientation"/> (it is normally worked out per job).
    /// </summary>
    public PrintSettings Pull(PrintSettings s, string ticketXml, bool landscape, bool takeOrientation)
    {
        var selected = Selected(ticketXml);
        var want = Choose(s, landscape);
        var result = s;

        if (Differs(MediaType, want.MediaType) is { } media)
        {
            result = result with { PaperType = InferPaperType(media), DriverMediaType = media.DisplayName };
        }
        if (Differs(Quality, want.Quality) is { } quality) result = result with { Quality = InferQuality(quality) };
        if (Differs(Color, want.Color) is { } color) result = result with { Color = InferColor(color) };
        if (Differs(Borderless, want.Borderless) is { } border)
        {
            var borderless = border.Key == Psk + "Borderless" || border.Text.Contains("borderless");
            if (borderless) result = result with { Margin = MarginPreset.None };
            else if (result.MarginMm <= 0) result = result with { Margin = MarginPreset.Default };
        }
        if (Differs(MediaSize, want.MediaSize) is { } size)
        {
            if (ChooseSize(PaperSize.A4)?.Key == size.Key) result = result with { Paper = PaperSize.A4 };
            else if (ChooseSize(PaperSize.Photo4x6)?.Key == size.Key) result = result with { Paper = PaperSize.Photo4x6 };
        }
        if (takeOrientation && Differs(Orientation, want.Orientation) is { } orientation)
        {
            if (orientation.Key == Psk + "Landscape") result = result with { Orientation = PaperOrientation.Landscape };
            else if (orientation.Key == Psk + "Portrait") result = result with { Orientation = PaperOrientation.Portrait };
        }
        return result;

        DriverOption? Differs(XName feature, DriverOption? wanted) =>
            selected.TryGetValue(feature, out var have) && have.Key != wanted?.Key ? have : null;
    }

    public static PaperType InferPaperType(DriverOption o)
    {
        var t = o.Text;
        if (o.Key == Psk + "Plain" || t.Contains("plain")) return PaperType.Plain;
        if (t.Contains("matte")) return PaperType.Matte;
        if (t.Contains("glossy") && !t.Contains("semi")) return PaperType.Glossy;
        if (t.Contains("photo") || t.Contains("gloss") || t.Contains("luster") || t.Contains("satin")) return PaperType.OtherPhoto;
        return PaperType.Plain;
    }

    private static Quality InferQuality(DriverOption o)
    {
        var t = o.Text;
        if (o.Key == Psk + "Draft" || t.Contains("draft") || t.Contains("fast")) return Core.Quality.InkSaver;
        if (o.Key == Psk + "Photographic" || t.Contains("photo")) return Core.Quality.Photo;
        if (o.Key == Psk + "High" || t.Contains("high")) return Core.Quality.High;
        return Core.Quality.Standard;
    }

    private static ColorMode InferColor(DriverOption o)
    {
        var t = o.Text;
        if (o.Key == Psk + "Monochrome" || t.Contains("mono")) return ColorMode.BlackOnly;
        if (o.Key == Psk + "Grayscale" || t.Contains("gray") || t.Contains("grey")) return ColorMode.Grayscale;
        return ColorMode.Color;
    }

    // ------------------------------------------------------------------ helpers

    private static DriverOption? First(IReadOnlyList<DriverOption> options, params Func<DriverOption, bool>[] tests)
    {
        foreach (var test in tests)
        {
            var match = options.FirstOrDefault(test);
            if (match != null) return match;
        }
        return null;
    }

    private static Func<DriverOption, bool> KeyIs(string keyword) => o => o.Key == Psk + keyword;

    private static Func<DriverOption, bool> Says(string words) => o => o.Text.Contains(words);

    /// <summary>A paper size within 1.5 mm of <paramref name="w"/> × <paramref name="h"/> microns, either way round.</summary>
    private static Func<DriverOption, bool> SizeIs(int w, int h) => o =>
    {
        var ow = Scored(o.Element, "MediaSizeWidth");
        var oh = Scored(o.Element, "MediaSizeHeight");
        if (ow == null || oh == null) return false;
        bool Near(int a, int b) => Math.Abs(a - b) <= 1500;
        return (Near(ow.Value, w) && Near(oh.Value, h)) || (Near(ow.Value, h) && Near(oh.Value, w));
    };

    private static int? Scored(XElement option, string keyword)
    {
        foreach (var sp in option.Elements(Psf + "ScoredProperty"))
        {
            var name = (string?)sp.Attribute("name");
            if (name == null || Resolve(sp, name) != Psk + keyword) continue;
            return int.TryParse((string?)sp.Element(Psf + "Value"), out var v) ? v : null;
        }
        return null;
    }

    private static string? DisplayName(XElement element)
    {
        foreach (var p in element.Elements(Psf + "Property"))
        {
            var name = (string?)p.Attribute("name");
            if (name != null && Resolve(p, name) == Psk + "DisplayName") return ((string?)p.Element(Psf + "Value"))?.Trim();
        }
        return null;
    }

    /// <summary>"psk:Plain" → {printschemakeywords}Plain, using the prefixes in scope at <paramref name="context"/>.</summary>
    private static XName Resolve(XElement context, string qname)
    {
        var colon = qname.IndexOf(':');
        if (colon < 0) return XName.Get(qname);
        var ns = context.GetNamespaceOfPrefix(qname[..colon]) ?? XNamespace.None;
        return ns + qname[(colon + 1)..];
    }
}
