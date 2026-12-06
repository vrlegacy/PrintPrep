using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using PrintPrep.App.Library;
using PrintPrep.App.Printing;
using PrintPrep.App.Updating;
using PrintPrep.Core.Driver;

namespace PrintPrep.App.Views;

/// <summary>Settings: the printer, a test page, remembered options, the shared library and version.</summary>
public sealed class SettingsView : UserControl
{
    private readonly AppState state;
    private readonly Form form = new();
    private readonly ComboBox printers = new() { MinWidth = 320, Margin = new Thickness(0, 0, 8, 0) };
    private string? testStatus;
    private string? updateStatus;
    private bool fillingPrinters;

    public SettingsView(AppState state)
    {
        this.state = state;

        form.Panel.MaxWidth = 720;
        form.Panel.HorizontalAlignment = HorizontalAlignment.Left;
        form.Panel.Margin = new Thickness(28, 20, 28, 28);
        form.Custom(new TextBlock { Text = "Settings", FontSize = 22, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 16) });

        form.Heading("Printer");
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 16) };
        var refresh = new Button { Content = "Refresh" };
        row.Children.Add(printers);
        row.Children.Add(refresh);
        form.Custom(row);
        form.Hint("PrintPrep prints straight through this printer's own driver. For the G2010, pick the printer that uses Canon's driver (usually “Canon G2010 series”).");
        form.DynamicHint(() => state.Driver.PrinterName == null ? null
            : $"Driver: {state.Driver.DriverName ?? "unknown"}" +
              (state.Driver.Caps is { } caps
                  ? $"\nMedia types from the driver: {string.Join(", ", caps.Options(DriverCapabilities.MediaType).Select(o => o.DisplayName))}" +
                    $"\nPrint qualities: {string.Join(", ", caps.Options(DriverCapabilities.Quality).Select(o => o.DisplayName))}"
                  : "\nThe driver's option lists couldn't be read; standard settings are used."));
        form.Switch("Open Canon's settings before each print", () => state.Prefs.ShowDriverDialog,
            v => state.UpdatePrefs(p => p with { ShowDriverDialog = v }),
            hint: "Print opens Canon's own Printing Preferences, already filled in from PrintPrep, so you can check or change them. Off: Print sends the job straight away.");
        form.Switch("Keep Canon's Printing Preferences in step with PrintPrep", () => state.Prefs.SyncPrinterPreferences,
            v => state.UpdatePrefs(p => p with { SyncPrinterPreferences = v }),
            hint: "Changes in PrintPrep (paper size, media type, quality, colour, borderless, orientation) are written to the printer's Printing Preferences, and changes made there come back into PrintPrep. Other apps printing to this printer start from these settings too.");
        form.DynamicHint(() => string.IsNullOrEmpty(state.Driver.Status) ? null : state.Driver.Status);
        form.Button("Print a test page", () =>
        {
            PrintJob.PrintTestPage(state, Window.GetWindow(this) ?? Application.Current.MainWindow, m =>
            {
                testStatus = m;
                form.Refresh();
            });
        });
        form.DynamicHint(() => testStatus);
        form.Hint("An A4 page with colour and grey bars, a 150 mm ruler and frames 3 and 5 mm from the edge: a quick check that the driver prints colour right and doesn't scale the page.");

        form.Heading("Print options");
        form.Switch("Remember print options between sessions", () => state.Prefs.RememberSettings,
            v => state.UpdatePrefs(p => p with { RememberSettings = v }),
            hint: "On: the next job starts with the options from the last one. Off: it starts from the defaults.");
        form.Button("Reset print options to defaults", () =>
        {
            if (MessageBox.Show(Window.GetWindow(this) ?? Application.Current.MainWindow,
                    "Set every print option back to its default?", "Reset print options",
                    MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
            {
                state.ResetSettings();
            }
        });

        form.Heading("Shared library");
        form.DynamicHint(() => state.Library.Status switch
        {
            LibraryStatus.Ready => $"Signed in{(state.Library.Email != null ? " as " + state.Library.Email : "")}: photos and PDFs in the " +
                "“PrintPrep Library” folder of your Google Drive are shared with the phone.",
            LibraryStatus.NotSetUp => "This build has no Google sign-in, so the shared library is off (see SHARED-LIBRARY.md in the repository).",
            _ => "Not signed in. Open Shared library to sign in with Google.",
        });
        form.Switch("Save photos and PDFs added from this PC to the shared library", () => state.Prefs.SaveAddedToLibrary,
            v => state.UpdatePrefs(p => p with { SaveAddedToLibrary = v }),
            hint: "While signed in, files you add to a job from this PC are uploaded once (original quality), so the phone has them too.");
        form.Button("Open shared library", () => state.Navigate(Screen.Library));
        form.Hint($"Downloaded originals are kept in {SharedLibrary.CacheDir}. Media added from this PC is read where it is and never changed.");

        form.Heading("About");
        var version = Assembly.GetExecutingAssembly().GetName().Version;
        form.Hint($"PrintPrep for Windows {version?.ToString(3) ?? ""}. Settings are saved in {AppState.PrefsPath}.");

        form.Heading("Updates");
        form.Button("Check for updates", () => _ = UpdatePrompt.CheckAsync(state, Window.GetWindow(this) ?? Application.Current.MainWindow,
            quiet: false, m =>
            {
                updateStatus = m;
                form.Refresh();
            }));
        form.DynamicHint(() => updateStatus);
        form.Switch("Check for updates when PrintPrep starts", () => state.Prefs.CheckForUpdates,
            v => state.UpdatePrefs(p => p with { CheckForUpdates = v }),
            hint: "New Windows builds come from the PrintPrep Releases page on GitHub. PrintPrep downloads the new version, replaces itself and restarts; nothing else to install.");

        Content = new ScrollViewer { Content = form.Panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        refresh.Click += (_, _) =>
        {
            FillPrinters();
            state.Driver.Load();
        };
        state.Library.Changed += () =>
        {
            if (IsVisible) form.Refresh();
        };
        state.Driver.Changed += () =>
        {
            if (IsVisible) form.Refresh();
        };
        printers.SelectionChanged += (_, _) =>
        {
            if (fillingPrinters || printers.SelectedItem is not string name) return;
            state.UpdatePrefs(p => p with { PrinterName = name });
        };
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) return;
            FillPrinters();
            form.Refresh();
        };
    }

    private void FillPrinters()
    {
        fillingPrinters = true;
        try
        {
            printers.Items.Clear();
            foreach (var name in WindowsPrinter.InstalledPrinters()) printers.Items.Add(name);
            var preferred = WindowsPrinter.PreferredPrinter(state.Prefs.PrinterName);
            if (preferred != null && printers.Items.Contains(preferred)) printers.SelectedItem = preferred;
            if (printers.Items.Count == 0)
            {
                printers.Items.Add(new ComboBoxItem { Content = "No printers found", IsEnabled = false });
                printers.SelectedIndex = 0;
            }
        }
        finally
        {
            fillingPrinters = false;
        }
    }
}
