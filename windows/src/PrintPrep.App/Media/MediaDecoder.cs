using System.Collections.Concurrent;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PrintPrep.App.Rendering;
using PrintPrep.Core;
using PrintPrep.Core.Storage;
using Windows.Data.Pdf;
using Windows.Storage.Streams;

namespace PrintPrep.App.Media;

/// <summary>
/// Turns originals from an <see cref="IMediaStore"/> into job items and pixels: photos through WIC
/// (WPF's decoders, which also read HEIC/WebP when Windows has those codecs) and PDFs through
/// Windows' own PDF renderer. It only reads from the store, never from disk directly.
/// </summary>
public sealed class MediaDecoder(IMediaStore store)
{
    private long nextId = 1;

    private readonly ConcurrentDictionary<string, Lazy<Task<PdfDocument>>> pdfs = new();
    private readonly ConcurrentDictionary<string, Lazy<Task<BitmapSource?>>> cache = new();

    /// <summary>One item per photo, one per PDF page.</summary>
    public async Task<IReadOnlyList<JobItem>> InspectAsync(MediaSource src)
    {
        if (src.Kind == MediaKind.Pdf)
        {
            var doc = await OpenPdfAsync(src.Key);
            var items = new List<JobItem>();
            for (uint i = 0; i < doc.PageCount; i++)
            {
                using var page = doc.GetPage(i);
                double w = page.Size.Width, h = page.Size.Height;
                // Page size is in 1/96 inch; store it at 300 dpi (only the ratio matters for layout).
                items.Add(new JobItem(
                    Interlocked.Increment(ref nextId), src.Key, ItemKind.PdfPage, (int)i,
                    Math.Max(1, (int)Math.Round(w * 300 / 96)), Math.Max(1, (int)Math.Round(h * 300 / 96)),
                    doc.PageCount > 1 ? $"{src.Name} · p{i + 1}" : src.Name));
            }
            return items;
        }

        var (sw, sh, orientation) = await Task.Run(async () =>
        {
            await using var s = await OpenSeekableAsync(src.Key);
            return ReadHeader(s);
        });
        var upright = orientation >= 5 ? (sh, sw) : (sw, sh);
        return [new JobItem(Interlocked.Increment(ref nextId), src.Key, ItemKind.Image, 0, upright.Item1, upright.Item2, src.Name)];
    }

    /// <summary>
    /// The item upright, with its longer side about <paramref name="longSidePx"/> (or its own size if smaller).
    /// Cached unless <paramref name="useCache"/> is false (printing loads full size once and lets it go).
    /// </summary>
    public Task<BitmapSource?> LoadAsync(JobItem item, int longSidePx, bool useCache = true)
    {
        if (!useCache) return LoadUncachedAsync(item, longSidePx);
        TrimCache();
        var key = $"{item.Source}|{item.PageIndex}|{longSidePx}";
        return cache.GetOrAdd(key, _ => new Lazy<Task<BitmapSource?>>(() => LoadUncachedAsync(item, longSidePx))).Value;
    }

    /// <summary>
    /// Loads and colour-filters every item on a sheet at the resolution <paramref name="dpi"/> needs.
    /// The result is what <see cref="SheetRenderer.Draw"/> takes.
    /// </summary>
    public async Task<IReadOnlyDictionary<long, BitmapSource>> PrepareAsync(
        Sheet sheet, PrintSettings s, int dpi, bool useCache = true)
    {
        var result = new Dictionary<long, BitmapSource>();
        var needs = sheet.Placements
            .GroupBy(p => p.Item.Id)
            .Select(g => (Item: g.First().Item, Px: g.Max(p => SheetRenderer.NeededPixels(p, s, dpi))));
        foreach (var (item, px) in needs)
        {
            var size = useCache ? Bucket(px) : px;
            var raw = await LoadAsync(item, size, useCache);
            if (raw == null) continue;
            if (!ColorFilter.IsActive(s))
            {
                result[item.Id] = raw;
                continue;
            }
            if (useCache)
            {
                var key = $"{item.Source}|{item.PageIndex}|{size}|{ColorFilter.Key(s)}";
                var filtered = await cache.GetOrAdd(key, _ => new Lazy<Task<BitmapSource?>>(
                    () => Task.Run<BitmapSource?>(() => ColorFilter.Apply(raw, s)))).Value;
                if (filtered != null) result[item.Id] = filtered;
            }
            else
            {
                result[item.Id] = await Task.Run(() => ColorFilter.Apply(raw, s));
            }
        }
        return result;
    }

    /// <summary>Preview sizes are rounded up to a few steps so small setting changes reuse the cache.</summary>
    private static int Bucket(int px)
    {
        int[] steps = [256, 512, 768, 1024, 1536, 2048, 3072, 4000];
        foreach (var step in steps) if (px <= step) return step;
        return steps[^1];
    }

    private void TrimCache()
    {
        // Previews of a big job could otherwise hold every photo in memory at several sizes.
        if (cache.Count > 150) cache.Clear();
    }

    /// <summary>Forget cached pixels and open PDFs, e.g. after the media list is cleared.</summary>
    public void ClearCache()
    {
        cache.Clear();
        pdfs.Clear();
    }

    private async Task<BitmapSource?> LoadUncachedAsync(JobItem item, int longSidePx)
    {
        try
        {
            if (item.Kind == ItemKind.PdfPage) return await RenderPdfPageAsync(item, longSidePx);
            return await Task.Run(async () =>
            {
                await using var s = await OpenSeekableAsync(item.Source);
                return DecodeImage(s, longSidePx);
            });
        }
        catch (Exception)
        {
            // A file that went missing or can't be decoded just leaves its cell empty.
            return null;
        }
    }

    // ------------------------------------------------------------------ photos

    private async Task<Stream> OpenSeekableAsync(string key)
    {
        var s = await store.OpenAsync(key);
        if (s.CanSeek) return s;
        var ms = new MemoryStream();
        await using (s) await s.CopyToAsync(ms);
        ms.Position = 0;
        return ms;
    }

    private const string JpegOrientation = "/app1/ifd/{ushort=274}";
    private const string TiffOrientation = "/ifd/{ushort=274}";

    private static (int W, int H, int Orientation) ReadHeader(Stream s)
    {
        var decoder = BitmapDecoder.Create(s, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
        var frame = decoder.Frames[0];
        return (frame.PixelWidth, frame.PixelHeight, ReadOrientation(frame));
    }

    private static int ReadOrientation(BitmapFrame frame)
    {
        try
        {
            if (frame.Metadata is not BitmapMetadata md) return 1;
            foreach (var q in new[] { JpegOrientation, TiffOrientation })
            {
                try
                {
                    if (md.ContainsQuery(q) && md.GetQuery(q) is ushort o && o is >= 1 and <= 8) return o;
                }
                catch (Exception)
                {
                    // This format has no such metadata block.
                }
            }
        }
        catch (Exception)
        {
            // No readable metadata.
        }
        return 1;
    }

    /// <summary>Decodes a photo upright (EXIF orientation applied), scaled down to <paramref name="longSidePx"/> if larger.</summary>
    private static BitmapSource DecodeImage(Stream s, int longSidePx)
    {
        var (w, h, orientation) = ReadHeader(s);
        s.Position = 0;
        var bi = new BitmapImage();
        bi.BeginInit();
        bi.CacheOption = BitmapCacheOption.OnLoad;
        bi.StreamSource = s;
        if (longSidePx > 0 && Math.Max(w, h) > longSidePx)
        {
            // Decode straight to the smaller size: much faster and lighter than scaling later.
            if (w >= h) bi.DecodePixelWidth = longSidePx;
            else bi.DecodePixelHeight = longSidePx;
        }
        bi.EndInit();
        bi.Freeze();

        Transform? t = orientation switch
        {
            2 => new ScaleTransform(-1, 1),
            3 => new RotateTransform(180),
            4 => new ScaleTransform(1, -1),
            5 => Group(new ScaleTransform(-1, 1), new RotateTransform(270)),
            6 => new RotateTransform(90),
            7 => Group(new ScaleTransform(-1, 1), new RotateTransform(90)),
            8 => new RotateTransform(270),
            _ => null,
        };
        if (t == null) return bi;
        var upright = new TransformedBitmap(bi, t);
        upright.Freeze();
        return upright;

        static Transform Group(params Transform[] parts)
        {
            var g = new TransformGroup();
            foreach (var p in parts) g.Children.Add(p);
            return g;
        }
    }

    // ------------------------------------------------------------------ PDFs

    private Task<PdfDocument> OpenPdfAsync(string key) =>
        pdfs.GetOrAdd(key, k => new Lazy<Task<PdfDocument>>(() => LoadPdfAsync(k))).Value;

    private async Task<PdfDocument> LoadPdfAsync(string key)
    {
        var ms = new MemoryStream();
        await using (var s = await store.OpenAsync(key)) await s.CopyToAsync(ms);
        ms.Position = 0;
        // The document keeps reading from this stream, so it stays open as long as the document.
        return await PdfDocument.LoadFromStreamAsync(ms.AsRandomAccessStream());
    }

    private async Task<BitmapSource?> RenderPdfPageAsync(JobItem item, int longSidePx)
    {
        var doc = await OpenPdfAsync(item.Source);
        if (item.PageIndex >= doc.PageCount) return null;
        using var page = doc.GetPage((uint)item.PageIndex);
        double w = page.Size.Width, h = page.Size.Height;
        var target = longSidePx > 0 ? longSidePx : 2480;
        var k = target / Math.Max(w, h);
        var options = new PdfPageRenderOptions
        {
            DestinationWidth = (uint)Math.Max(1, Math.Round(w * k)),
            DestinationHeight = (uint)Math.Max(1, Math.Round(h * k)),
        };
        using var ras = new InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(ras, options);
        ras.Seek(0);
        return await Task.Run(() =>
        {
            using var png = ras.AsStream();
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.StreamSource = png;
            bi.EndInit();
            bi.Freeze();
            return (BitmapSource)bi;
        });
    }
}
