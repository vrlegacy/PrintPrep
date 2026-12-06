using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Windows;
using PrintPrep.Core.Updates;

namespace PrintPrep.App.Updating;

/// <summary>
/// Updates PrintPrep from the repository's Releases page: finds the newest Windows build, downloads its
/// exe next to the running one, swaps the two (Windows lets a running exe be renamed, not overwritten)
/// and restarts. The old exe is left as "*.old" and deleted on the next start.
/// </summary>
public static class Updater
{
    private const string OldSuffix = ".old";
    private const string PartSuffix = ".update";

    private static readonly HttpClient Http = CreateClient();

    public static Version CurrentVersion =>
        ReleaseFeed.Normalize(Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0));

    /// <summary>The running exe; null when it can't be told (then updates are downloaded, not installed).</summary>
    private static string? ExePath =>
        Environment.ProcessPath is { } p && p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            && !Path.GetFileName(p).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase) ? p : null;

    /// <summary>The newest Windows release if it is newer than this one; null if PrintPrep is up to date.</summary>
    public static async Task<WindowsRelease?> CheckAsync(CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, ReleaseFeed.ReleasesApi);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var response = await Http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync(ct);
        return ReleaseFeed.NewerThan(json, CurrentVersion);
    }

    /// <summary>
    /// Downloads <paramref name="release"/> and puts it in place of the running exe. Returns true when it is
    /// ready to restart. Where the exe's folder can't be written to, the new exe goes to Downloads instead
    /// and its path is returned in <paramref name="savedTo"/>.
    /// </summary>
    public static async Task<(bool Installed, string? SavedTo)> DownloadAsync(
        WindowsRelease release, IProgress<double>? progress, CancellationToken ct = default)
    {
        var exe = ExePath;
        string target;
        if (exe != null && CanWrite(Path.GetDirectoryName(exe)!)) target = exe + PartSuffix;
        else
        {
            var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            Directory.CreateDirectory(downloads);
            target = Path.Combine(downloads, Path.GetFileName(new Uri(release.DownloadUrl).LocalPath));
            exe = null;
        }

        await DownloadToAsync(release, target, progress, ct);
        if (exe == null) return (false, target);

        // Swap: running exe → *.old, new exe → the running exe's name. Undo the first step if the second fails.
        var old = exe + OldSuffix;
        File.Move(exe, old, overwrite: true);
        try
        {
            File.Move(target, exe);
        }
        catch
        {
            File.Move(old, exe);
            throw;
        }
        return (true, null);
    }

    /// <summary>Starts the (new) exe and closes this one.</summary>
    public static void Restart()
    {
        if (ExePath is { } exe) Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! });
        Application.Current.Shutdown();
    }

    /// <summary>Deletes what an earlier update left behind (the previous exe, a half-finished download).</summary>
    public static void CleanUp()
    {
        if (ExePath is not { } exe) return;
        _ = Task.Run(async () =>
        {
            // The previous PrintPrep may still be closing for a moment after starting this one.
            for (var attempt = 0; attempt < 10; attempt++)
            {
                try
                {
                    foreach (var leftover in new[] { exe + OldSuffix, exe + PartSuffix })
                        if (File.Exists(leftover)) File.Delete(leftover);
                    return;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                await Task.Delay(1000);
            }
        });
    }

    private static async Task DownloadToAsync(WindowsRelease release, string target, IProgress<double>? progress, CancellationToken ct)
    {
        var partial = target + ".part";
        try
        {
            using (var response = await Http.GetAsync(release.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                response.EnsureSuccessStatusCode();
                var total = response.Content.Headers.ContentLength ?? release.Size;
                await using var body = await response.Content.ReadAsStreamAsync(ct);
                await using var file = File.Create(partial);
                var buffer = new byte[1 << 16];
                long done = 0;
                int read;
                while ((read = await body.ReadAsync(buffer, ct)) > 0)
                {
                    await file.WriteAsync(buffer.AsMemory(0, read), ct);
                    done += read;
                    if (total > 0) progress?.Report((double)done / total);
                }
                if (release.Size > 0 && done != release.Size)
                    throw new IOException($"The download stopped early ({done / 1048576} of {release.Size / 1048576} MB). Try again.");
            }
            File.Move(partial, target, overwrite: true);
        }
        finally
        {
            if (File.Exists(partial)) File.Delete(partial);
        }
    }

    private static bool CanWrite(string folder)
    {
        try
        {
            var probe = Path.Combine(folder, $".printprep-write-test-{Environment.ProcessId}");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        // GitHub's API refuses requests without a User-Agent.
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("PrintPrep-Windows", CurrentVersion.ToString()));
        return http;
    }
}
