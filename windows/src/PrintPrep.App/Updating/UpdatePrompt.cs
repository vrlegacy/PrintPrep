using System.Windows;
using PrintPrep.Core.Updates;

namespace PrintPrep.App.Updating;

/// <summary>The update flow the user sees: check, ask, download with progress, restart.</summary>
public static class UpdatePrompt
{
    private static bool busy;

    /// <summary>
    /// Checks for a newer Windows build and offers it. <paramref name="quiet"/> is the check when PrintPrep
    /// starts: it says nothing if there is no update or no internet, and doesn't ask again about a version
    /// the user said "No" to. <paramref name="status"/> gets short progress lines for the Settings screen.
    /// </summary>
    public static async Task CheckAsync(AppState state, Window owner, bool quiet, Action<string?>? status = null)
    {
        if (busy) return;
        busy = true;
        try
        {
            status?.Invoke("Checking for updates…");
            WindowsRelease? release;
            try
            {
                release = await Updater.CheckAsync();
            }
            catch (Exception e)
            {
                status?.Invoke(quiet ? null : $"Couldn't check for updates: {e.Message}");
                return;
            }

            var current = Updater.CurrentVersion.ToString(3);
            if (release == null)
            {
                status?.Invoke($"PrintPrep {current} is the newest version.");
                return;
            }
            var version = release.Version.ToString(3);
            if (quiet && state.Prefs.SkippedUpdate == version)
            {
                status?.Invoke(null);
                return;
            }

            var answer = MessageBox.Show(owner,
                $"PrintPrep for Windows {version} is available. You have {current}.\n\n" +
                $"Update now? It downloads about {Math.Max(1, release.Size / 1048576)} MB, then PrintPrep restarts. " +
                "Your print options are kept; the media in the current job is not.",
                "Update PrintPrep", MessageBoxButton.YesNo, MessageBoxImage.Information);
            if (answer != MessageBoxResult.Yes)
            {
                state.UpdatePrefs(p => p with { SkippedUpdate = version });
                status?.Invoke($"PrintPrep {version} is available: Check for updates to install it.");
                return;
            }

            var progress = new Progress<double>(f => status?.Invoke($"Downloading PrintPrep {version}… {f:P0}"));
            (bool Installed, string? SavedTo) result;
            try
            {
                result = await Updater.DownloadAsync(release, progress);
            }
            catch (Exception e)
            {
                status?.Invoke($"The update didn't finish: {e.Message}");
                MessageBox.Show(owner, $"The update didn't finish: {e.Message}\n\nPrintPrep {current} is still in place.",
                    "Update PrintPrep", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!result.Installed)
            {
                status?.Invoke($"PrintPrep {version} was saved to {result.SavedTo}.");
                MessageBox.Show(owner,
                    $"PrintPrep can't replace itself in the folder it runs from, so the new version was saved here:\n\n{result.SavedTo}\n\n" +
                    "Close PrintPrep and run that file instead.",
                    "Update PrintPrep", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            status?.Invoke($"Restarting into PrintPrep {version}…");
            state.SavePrefs();
            Updater.Restart();
        }
        finally
        {
            busy = false;
        }
    }
}
