using PrintPrep.App.Library;
using PrintPrep.App.Media;
using PrintPrep.App.Printing;
using PrintPrep.Core;
using PrintPrep.Core.Storage;

namespace PrintPrep.App;

public enum Screen { Media, Prep, Preview, Library, Settings }

/// <summary>
/// The current job (media + print settings) and app preferences, shared by all four screens.
/// Everything runs on the UI thread; screens listen to the change events.
/// </summary>
public sealed class AppState
{
    public static readonly string PrefsPath = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PrintPrep", "settings.json");

    /// <summary>Files on this PC, plus the shared library once signed in.</summary>
    public RoutingStore Store { get; }

    /// <summary>The photos and PDFs shared with the phone through Google Drive.</summary>
    public SharedLibrary Library { get; }
    public MediaDecoder Decoder { get; }
    public WindowsPrinter Printer { get; }

    /// <summary>The printer driver's options and the sync with its Printing Preferences.</summary>
    public DriverSync Driver { get; }

    public AppPrefs Prefs { get; private set; }
    public IReadOnlyList<JobItem> Items { get; private set; } = [];
    public PrintSettings Settings { get; private set; }
    public bool Importing { get; private set; }

    private PrintPlan? plan;

    /// <summary>The layout of the current items with the current settings.</summary>
    public PrintPlan Plan => plan ??= LayoutEngine.Plan(Items, Settings);

    /// <summary>Items added, removed or edited.</summary>
    public event Action? ItemsChanged;

    /// <summary>Any print option changed.</summary>
    public event Action? SettingsChanged;

    public event Action<Screen>? NavigateRequested;

    public AppState(IMediaStore local)
    {
        Store = new RoutingStore(local);
        Library = new SharedLibrary(Store);
        Decoder = new MediaDecoder(Store);
        Printer = new WindowsPrinter(Decoder);
        Prefs = AppPrefs.Load(PrefsPath);
        Settings = Prefs.RememberSettings ? Prefs.Print : new PrintSettings();
        Driver = new DriverSync(this);
    }

    public void Navigate(Screen screen) => NavigateRequested?.Invoke(screen);

    // ------------------------------------------------------------------ settings

    public void Update(Func<PrintSettings, PrintSettings> change)
    {
        var next = change(Settings);
        if (next == Settings) return;
        Settings = next;
        plan = null;
        SettingsChanged?.Invoke();
    }

    public void SetColor(ColorMode c) => Update(s => s.WithColor(c));

    public void ResetSettings() => Update(_ => new PrintSettings());

    public void UpdatePrefs(Func<AppPrefs, AppPrefs> change)
    {
        var before = Prefs;
        Prefs = change(Prefs);
        SavePrefs();
        if (Prefs.PrinterName != before.PrinterName) Driver.Load();
        if (Prefs.SyncPrinterPreferences && !before.SyncPrinterPreferences) Driver.Push();
    }

    public void SavePrefs()
    {
        try
        {
            Prefs = Prefs with { Print = Settings };
            Prefs.Save(PrefsPath);
        }
        catch (Exception)
        {
            // Not being able to save preferences shouldn't stop printing.
        }
    }

    // ------------------------------------------------------------------ media

    /// <summary>Adds photos and PDFs from this PC. Returns the names of files that couldn't be added.</summary>
    public async Task<IReadOnlyList<string>> AddFilesAsync(IEnumerable<string> paths)
    {
        var list = paths.ToList();
        AddResult result;
        try
        {
            result = await Store.AddFilesAsync(list);
        }
        catch (Exception e)
        {
            return [e.Message];
        }
        var problems = await AddSourcesAsync(result.Added);
        problems.InsertRange(0, result.Skipped.Select(n => $"{n} (not a photo or PDF)"));

        // Keep a copy in the shared library too, for the phone; this runs on after the job has the files.
        if (Prefs.SaveAddedToLibrary && Library.Ready && result.Added.Count > 0)
            _ = Library.UploadAsync(result.Added.Select(a => a.Key), skipDuplicates: true);
        return problems;
    }

    /// <summary>Adds files from the shared library to the job.</summary>
    public Task<List<string>> AddFromLibraryAsync(IEnumerable<LibraryFile> files) =>
        AddSourcesAsync(files.Select(DriveMediaStore.SourceOf).ToList());

    private async Task<List<string>> AddSourcesAsync(IReadOnlyList<MediaSource> sources)
    {
        Importing = true;
        ItemsChanged?.Invoke();
        var problems = new List<string>();
        try
        {
            var added = new List<JobItem>();
            foreach (var src in sources)
            {
                try
                {
                    added.AddRange(await Decoder.InspectAsync(src));
                }
                catch (Exception e)
                {
                    problems.Add($"{src.Name} ({e.Message})");
                }
            }
            SetItems([.. Items, .. added]);
        }
        finally
        {
            Importing = false;
            ItemsChanged?.Invoke();
        }
        return problems;
    }

    public void RemoveItem(long id) => SetItems(Items.Where(i => i.Id != id).ToList());

    public void ClearItems()
    {
        SetItems([]);
        Decoder.ClearCache();
    }

    public void EditItem(long id, Func<ItemEdit, ItemEdit> change) =>
        SetItems(Items.Select(i => i.Id == id ? i with { Edit = change(i.Edit) } : i).ToList());

    /// <summary>Moves an item one place earlier (-1) or later (+1) in the job.</summary>
    public void MoveItem(long id, int delta)
    {
        var list = Items.ToList();
        var from = list.FindIndex(i => i.Id == id);
        var to = from + delta;
        if (from < 0 || to < 0 || to >= list.Count) return;
        (list[from], list[to]) = (list[to], list[from]);
        SetItems(list);
    }

    private void SetItems(IReadOnlyList<JobItem> items)
    {
        Items = items;
        plan = null;
        ItemsChanged?.Invoke();
    }
}
