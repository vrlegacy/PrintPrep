namespace PrintPrep.Core.Storage;

public enum MediaKind { Image, Pdf }

/// <summary>
/// One original file the user added: a photo or a whole PDF. <see cref="Key"/> is what the store
/// needs to open it again; every <see cref="JobItem.Source"/> is one of these keys.
/// </summary>
public sealed record MediaSource(string Key, string Name, MediaKind Kind);

/// <summary>
/// Where originals live. The app never reads files directly: it asks the store for the original
/// bytes and decodes them itself, so the store can change without touching layout or printing.
///
/// Phase 1 has one store, <c>LocalFileStore</c>, which reads files where they already are on this PC.
/// Phase 2 (storage shared between phone and PC at original quality) adds another implementation
/// whose keys point at the shared copy, and nothing else needs to change.
/// </summary>
public interface IMediaStore
{
    /// <summary>Shown in Settings, e.g. "Files on this PC".</summary>
    string DisplayName { get; }

    /// <summary>
    /// Adds files from this PC. Files that aren't photos or PDFs are skipped and named in
    /// <see cref="AddResult.Skipped"/>.
    /// </summary>
    Task<AddResult> AddFilesAsync(IEnumerable<string> paths, CancellationToken ct = default);

    /// <summary>Opens the original, full-quality bytes of a source. The caller disposes the stream.</summary>
    Task<Stream> OpenAsync(string key, CancellationToken ct = default);
}

public sealed record AddResult(IReadOnlyList<MediaSource> Added, IReadOnlyList<string> Skipped);

public static class MediaTypes
{
    public static readonly IReadOnlyList<string> ImageExtensions =
        [".jpg", ".jpeg", ".jpe", ".png", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".heic", ".heif", ".jxr", ".wdp"];

    public const string PdfExtension = ".pdf";

    /// <summary>Photo or PDF by file extension; null for anything else.</summary>
    public static MediaKind? KindOf(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == PdfExtension) return MediaKind.Pdf;
        return ImageExtensions.Contains(ext) ? MediaKind.Image : null;
    }
}

/// <summary>Phase 1 store: the files stay where they are; the key is the full path.</summary>
public sealed class LocalFileStore : IMediaStore
{
    public string DisplayName => "Files on this PC (read where they are, never copied or changed)";

    public Task<AddResult> AddFilesAsync(IEnumerable<string> paths, CancellationToken ct = default)
    {
        var added = new List<MediaSource>();
        var skipped = new List<string>();
        foreach (var path in paths)
        {
            ct.ThrowIfCancellationRequested();
            var full = Path.GetFullPath(path);
            var kind = MediaTypes.KindOf(full);
            if (kind == null || !File.Exists(full)) skipped.Add(Path.GetFileName(full));
            else added.Add(new MediaSource(full, Path.GetFileName(full), kind.Value));
        }
        return Task.FromResult(new AddResult(added, skipped));
    }

    public Task<Stream> OpenAsync(string key, CancellationToken ct = default) =>
        Task.FromResult<Stream>(new FileStream(key, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, useAsync: false));
}
