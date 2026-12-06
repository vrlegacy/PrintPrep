using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PrintPrep.Core.Storage;

/// <summary>A photo or PDF in the shared library.</summary>
public sealed record LibraryFile(
    string Id,
    string Name,
    string MimeType,
    long? Size,
    DateTimeOffset? Created,
    string? ThumbnailLink,
    string? From)
{
    public MediaKind? Kind => MimeType == "application/pdf" ? MediaKind.Pdf
        : MimeType.StartsWith("image/", StringComparison.Ordinal) ? MediaKind.Image
        : MediaTypes.KindOf(Name);
}

/// <summary>
/// The shared PrintPrep library in the user's Google Drive: one folder, "PrintPrep Library", holding
/// the original files exactly as added from the phone or the PC. Both apps sign in to the same Google
/// account and use the same Google Cloud project with the drive.file scope, so they see the same
/// folder and files (and nothing else in the user's Drive).
///
/// The Android app uses the same folder name and the same appProperties; keep them in step with
/// app/src/main/java/io/printprep/app/data/SharedLibrary.kt.
/// </summary>
public sealed class DriveLibrary(HttpClient http, Func<CancellationToken, Task<string>> accessToken)
{
    public const string FolderName = "PrintPrep Library";
    public const string FolderMarker = "printprepLibrary";
    public const string FileMarker = "printprep";
    public const string FromProperty = "from";

    private const string Api = "https://www.googleapis.com/drive/v3/files";
    private const string UploadApi = "https://www.googleapis.com/upload/drive/v3/files";
    private const string FileFields = "id,name,mimeType,size,createdTime,thumbnailLink,appProperties";

    private string? folderId;

    /// <summary>The library folder's id, creating the folder the first time.</summary>
    public async Task<string> FolderIdAsync(CancellationToken ct = default)
    {
        if (folderId != null) return folderId;
        var q = $"mimeType='application/vnd.google-apps.folder' and trashed=false and appProperties has {{ key='{FolderMarker}' and value='1' }}";
        var list = await SendJsonAsync(HttpMethod.Get,
            $"{Api}?q={Uri.EscapeDataString(q)}&orderBy=createdTime&pageSize=10&fields=files(id)&spaces=drive", null, ct);
        var existing = list["files"]?.AsArray().FirstOrDefault()?["id"]?.GetValue<string>();
        if (existing != null) return folderId = existing;

        var body = new JsonObject
        {
            ["name"] = FolderName,
            ["mimeType"] = "application/vnd.google-apps.folder",
            ["appProperties"] = new JsonObject { [FolderMarker] = "1" },
        };
        var created = await SendJsonAsync(HttpMethod.Post, $"{Api}?fields=id", body, ct);
        return folderId = created["id"]!.GetValue<string>();
    }

    /// <summary>The signed-in Google account's email address, to show who the library belongs to.</summary>
    public async Task<string?> AccountEmailAsync(CancellationToken ct = default)
    {
        var json = await SendJsonAsync(HttpMethod.Get, "https://www.googleapis.com/drive/v3/about?fields=user(emailAddress)", null, ct);
        return json["user"]?["emailAddress"]?.GetValue<string>();
    }

    /// <summary>Everything in the library, newest first.</summary>
    public async Task<IReadOnlyList<LibraryFile>> ListAsync(CancellationToken ct = default)
    {
        var folder = await FolderIdAsync(ct);
        var q = $"'{folder}' in parents and trashed=false";
        var result = new List<LibraryFile>();
        string? page = null;
        do
        {
            var url = $"{Api}?q={Uri.EscapeDataString(q)}&orderBy=createdTime desc&pageSize=200" +
                $"&fields={Uri.EscapeDataString($"nextPageToken,files({FileFields})")}&spaces=drive" +
                (page != null ? $"&pageToken={Uri.EscapeDataString(page)}" : "");
            var json = await SendJsonAsync(HttpMethod.Get, url, null, ct);
            foreach (var f in json["files"]?.AsArray() ?? new JsonArray()) if (f != null) result.Add(Parse(f));
            page = json["nextPageToken"]?.GetValue<string>();
        } while (page != null);
        return result;
    }

    /// <summary>Uploads one original file, unchanged. <paramref name="from"/> is "windows" or "android".</summary>
    public async Task<LibraryFile> UploadAsync(Stream content, string name, string mimeType, string from, CancellationToken ct = default)
    {
        var folder = await FolderIdAsync(ct);
        var meta = new JsonObject
        {
            ["name"] = name,
            ["parents"] = new JsonArray(folder),
            ["appProperties"] = new JsonObject { [FileMarker] = "1", [FromProperty] = from },
        };

        // Resumable upload: one request for the metadata, one for the bytes; works for any size.
        using var start = new HttpRequestMessage(HttpMethod.Post,
            $"{UploadApi}?uploadType=resumable&fields={Uri.EscapeDataString(FileFields)}")
        {
            Content = new StringContent(meta.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        start.Headers.Add("X-Upload-Content-Type", mimeType);
        using var session = await SendAsync(start, ct);
        var location = session.Headers.Location ?? throw new HttpRequestException("Drive gave no upload address");

        using var put = new HttpRequestMessage(HttpMethod.Put, location) { Content = new StreamContent(content) };
        put.Content.Headers.ContentType = new MediaTypeHeaderValue(mimeType);
        using var done = await SendAsync(put, ct);
        var json = JsonNode.Parse(await done.Content.ReadAsStringAsync(ct))!;
        return Parse(json);
    }

    /// <summary>Copies a file's original bytes into <paramref name="target"/>.</summary>
    public async Task DownloadAsync(string id, Stream target, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Api}/{Uri.EscapeDataString(id)}?alt=media");
        using var response = await SendAsync(request, ct, HttpCompletionOption.ResponseHeadersRead);
        await using var body = await response.Content.ReadAsStreamAsync(ct);
        await body.CopyToAsync(target, ct);
    }

    /// <summary>The small preview image Drive makes for photos and PDFs; null if there is none.</summary>
    public async Task<byte[]?> ThumbnailAsync(LibraryFile file, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(file.ThumbnailLink)) return null;
        using var request = new HttpRequestMessage(HttpMethod.Get, file.ThumbnailLink);
        try
        {
            using var response = await SendAsync(request, ct);
            return await response.Content.ReadAsByteArrayAsync(ct);
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    /// <summary>Moves a file to the Drive trash (it can be restored from there for 30 days).</summary>
    public async Task TrashAsync(string id, CancellationToken ct = default) =>
        await SendJsonAsync(HttpMethod.Patch, $"{Api}/{Uri.EscapeDataString(id)}?fields=id", new JsonObject { ["trashed"] = true }, ct);

    // ------------------------------------------------------------------ plumbing

    private static LibraryFile Parse(JsonNode f) => new(
        f["id"]!.GetValue<string>(),
        f["name"]?.GetValue<string>() ?? "(no name)",
        f["mimeType"]?.GetValue<string>() ?? "application/octet-stream",
        long.TryParse(f["size"]?.GetValue<string>(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var size) ? size : null,
        DateTimeOffset.TryParse(f["createdTime"]?.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) ? t : null,
        f["thumbnailLink"]?.GetValue<string>(),
        f["appProperties"]?[FromProperty]?.GetValue<string>());

    private async Task<JsonNode> SendJsonAsync(HttpMethod method, string url, JsonNode? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, url);
        if (body != null) request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        return string.IsNullOrWhiteSpace(text) ? new JsonObject() : JsonNode.Parse(text)!;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct,
        HttpCompletionOption completion = HttpCompletionOption.ResponseContentRead)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await accessToken(ct));
        var response = await http.SendAsync(request, completion, ct);
        if (response.IsSuccessStatusCode) return response;
        var detail = await response.Content.ReadAsStringAsync(ct);
        response.Dispose();
        throw new DriveException(response.StatusCode, Message(detail));
    }

    private static string Message(string body)
    {
        try
        {
            return JsonNode.Parse(body)?["error"]?["message"]?.GetValue<string>() ?? body;
        }
        catch (JsonException)
        {
            return body;
        }
    }
}

public sealed class DriveException(HttpStatusCode status, string message) : Exception($"Google Drive: {message}")
{
    public HttpStatusCode Status { get; } = status;
}

/// <summary>
/// Keys "gdrive:&lt;file id&gt;" name originals in the shared library. Opening one downloads the original
/// once into a local cache folder; after that it is read from there.
/// </summary>
public sealed class DriveMediaStore(DriveLibrary library, string cacheDir, string from) : IMediaStore
{
    public const string Prefix = "gdrive:";

    public string DisplayName => "Shared library in Google Drive";

    public static bool Owns(string key) => key.StartsWith(Prefix, StringComparison.Ordinal);

    public static string KeyOf(LibraryFile file) => Prefix + file.Id;

    public static MediaSource SourceOf(LibraryFile file) =>
        new(KeyOf(file), file.Name, file.Kind ?? MediaKind.Image);

    /// <summary>Uploads files from this PC into the library and returns them as library sources.</summary>
    public async Task<AddResult> AddFilesAsync(IEnumerable<string> paths, CancellationToken ct = default)
    {
        var added = new List<MediaSource>();
        var skipped = new List<string>();
        foreach (var path in paths)
        {
            var name = Path.GetFileName(path);
            var kind = MediaTypes.KindOf(path);
            if (kind == null || !File.Exists(path))
            {
                skipped.Add(name);
                continue;
            }
            await using var stream = File.OpenRead(path);
            var file = await library.UploadAsync(stream, name, MimeOf(path), from, ct);
            added.Add(SourceOf(file));
        }
        return new AddResult(added, skipped);
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<Task<string>>> downloads = new();

    public async Task<Stream> OpenAsync(string key, CancellationToken ct = default)
    {
        var id = key[Prefix.Length..];
        // One download per file even when the thumbnail, preview and print ask for it at once.
        var lazy = downloads.GetOrAdd(id, _ => new Lazy<Task<string>>(() => DownloadOnceAsync(id)));
        string path;
        try
        {
            path = await lazy.Value.WaitAsync(ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            downloads.TryRemove(id, out _);
            throw;
        }
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    }

    /// <summary>Where a library file is kept on this PC once downloaded.</summary>
    public string CachePathOf(string id) =>
        Path.Combine(cacheDir, new string(id.Where(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-').ToArray()) + ".bin");

    private async Task<string> DownloadOnceAsync(string id)
    {
        Directory.CreateDirectory(cacheDir);
        var cached = CachePathOf(id);
        if (File.Exists(cached)) return cached;
        var partial = cached + ".part";
        await using (var output = File.Create(partial)) await library.DownloadAsync(id, output);
        File.Move(partial, cached, overwrite: true);
        return cached;
    }

    public static string MimeOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf",
        ".jpg" or ".jpeg" or ".jpe" => "image/jpeg",
        ".png" => "image/png",
        ".bmp" => "image/bmp",
        ".gif" => "image/gif",
        ".tif" or ".tiff" => "image/tiff",
        ".webp" => "image/webp",
        ".heic" => "image/heic",
        ".heif" => "image/heif",
        _ => "application/octet-stream",
    };
}

/// <summary>Sends each key to the store it belongs to: shared-library keys to Drive, the rest to this PC.</summary>
public sealed class RoutingStore(IMediaStore local) : IMediaStore
{
    /// <summary>Set once the user has signed in to the shared library; null while signed out.</summary>
    public DriveMediaStore? Shared { get; set; }

    public string DisplayName => Shared == null ? local.DisplayName : $"{local.DisplayName}; {Shared.DisplayName}";

    public Task<AddResult> AddFilesAsync(IEnumerable<string> paths, CancellationToken ct = default) =>
        local.AddFilesAsync(paths, ct);

    public Task<Stream> OpenAsync(string key, CancellationToken ct = default)
    {
        if (!DriveMediaStore.Owns(key)) return local.OpenAsync(key, ct);
        return Shared?.OpenAsync(key, ct) ?? throw new InvalidOperationException("Sign in to the shared library to open this file.");
    }
}
