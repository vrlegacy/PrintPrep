using System.Text.Json;

namespace PrintPrep.Core.Updates;

/// <summary>A published Windows build on the repository's Releases page.</summary>
public sealed record WindowsRelease(Version Version, string Name, string DownloadUrl, long Size, string PageUrl);

/// <summary>
/// Finds the newest Windows build among the repository's releases. Windows and Android releases sit
/// side by side there: Windows ones are tagged "windows-v0.1.n" and carry PrintPrep-Windows-0.1.n.exe;
/// Android ones ("build-n") are skipped, as are drafts and pre-releases.
/// </summary>
public static class ReleaseFeed
{
    /// <summary>The releases list; it is public, so no sign-in is needed.</summary>
    public const string ReleasesApi = "https://api.github.com/repos/vrlegacy/PrintPrep/releases?per_page=50";

    public const string TagPrefix = "windows-v";
    public const string AssetPrefix = "PrintPrep-Windows-";

    /// <summary>The newest Windows release in a GitHub releases list (JSON array); null if there is none.</summary>
    public static WindowsRelease? Newest(string releasesJson)
    {
        using var doc = JsonDocument.Parse(releasesJson);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
        WindowsRelease? best = null;
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            if (Bool(r, "draft") || Bool(r, "prerelease")) continue;
            var tag = Str(r, "tag_name");
            if (tag == null || !tag.StartsWith(TagPrefix, StringComparison.Ordinal)) continue;
            if (!Version.TryParse(tag[TagPrefix.Length..], out var version)) continue;
            if (!r.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) continue;

            foreach (var a in assets.EnumerateArray())
            {
                var name = Str(a, "name");
                var url = Str(a, "browser_download_url");
                if (name == null || url == null) continue;
                if (!name.StartsWith(AssetPrefix, StringComparison.OrdinalIgnoreCase) ||
                    !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                var size = a.TryGetProperty("size", out var s) && s.TryGetInt64(out var n) ? n : 0;
                var release = new WindowsRelease(Normalize(version), Str(r, "name") ?? tag, url, size, Str(r, "html_url") ?? "");
                if (best == null || release.Version > best.Version) best = release;
                break;
            }
        }
        return best;
    }

    /// <summary>The newest Windows release if it is newer than <paramref name="current"/>; otherwise null.</summary>
    public static WindowsRelease? NewerThan(string releasesJson, Version current) =>
        Newest(releasesJson) is { } r && r.Version > Normalize(current) ? r : null;

    /// <summary>Major.minor.build, so 0.1.4 and 0.1.4.0 (the assembly's form) compare equal.</summary>
    public static Version Normalize(Version v) => new(v.Major, Math.Max(v.Minor, 0), Math.Max(v.Build, 0));

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}
