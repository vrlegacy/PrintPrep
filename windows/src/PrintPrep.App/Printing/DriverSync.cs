using System.Printing;
using System.Windows;
using System.Windows.Threading;
using PrintPrep.Core;
using PrintPrep.Core.Driver;

namespace PrintPrep.App.Printing;

/// <summary>
/// Keeps PrintPrep and the printer driver's Printing Preferences in step:
/// <list type="bullet">
/// <item>reads the driver's own option lists (Canon's media types, qualities, …);</item>
/// <item>writes each change made in PrintPrep into the printer's Printing Preferences, so Canon's dialog
/// shows the same choices wherever it is opened;</item>
/// <item>takes changes made in Canon's dialog back into PrintPrep (when the app comes back to the front,
/// and after Canon's dialog is used from inside the app).</item>
/// </list>
/// </summary>
public sealed class DriverSync
{
    private readonly AppState state;
    private readonly DispatcherTimer pushTimer = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private string? pushedSignature;
    private DateTime lastPush = DateTime.MinValue;
    private bool pushFailed;
    private bool pulling;

    public string? PrinterName { get; private set; }
    public string? DriverName { get; private set; }
    public DriverCapabilities? Caps { get; private set; }

    /// <summary>A line about the last sync, for Settings.</summary>
    public string Status { get; private set; } = "";

    /// <summary>The printer, its driver options or the sync status changed.</summary>
    public event Action? Changed;

    public DriverSync(AppState state)
    {
        this.state = state;
        pushTimer.Tick += (_, _) =>
        {
            pushTimer.Stop();
            Push();
        };
        state.SettingsChanged += ScheduleSync;
        state.ItemsChanged += ScheduleSync;
    }

    /// <summary>Finds the printer (saved, else the Canon G2010) and reads its driver's options.</summary>
    public void Load()
    {
        PrinterName = WindowsPrinter.PreferredPrinter(state.Prefs.PrinterName);
        var queue = WindowsPrinter.FindQueue(PrinterName);
        Caps = queue != null ? WindowsPrinter.LoadCapabilities(queue) : null;
        DriverName = queue != null ? WindowsPrinter.DriverName(queue) : null;
        pushedSignature = null;
        pushFailed = false;
        Status = queue == null ? "No printer found." : Caps == null ? "Couldn't read the driver's options; using standard settings." : "";
        Changed?.Invoke();
    }

    /// <summary>What the driver will be told for the current job, in its own words; null if unknown.</summary>
    public string? Summary(PrintSettings s, bool landscape)
    {
        if (Caps == null) return null;
        var c = Caps.Choose(s, landscape);
        var parts = new List<string>();
        if (c.MediaType != null) parts.Add($"Media Type: {c.MediaType.DisplayName}");
        if (c.Quality != null) parts.Add($"Print Quality: {c.Quality.DisplayName}");
        if (c.MediaSize != null) parts.Add($"Paper Size: {c.MediaSize.DisplayName}");
        if (c.Orientation != null) parts.Add(c.Orientation.DisplayName);
        if (c.Borderless != null) parts.Add(s.MarginMm <= 0 ? "Borderless" : "With margins");
        if (c.Color != null) parts.Add(c.Color.DisplayName);
        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    private void ScheduleSync()
    {
        if (pulling || !state.Prefs.SyncPrinterPreferences) return;
        pushTimer.Stop();
        pushTimer.Start();
    }

    /// <summary>Writes PrintPrep's settings into the printer's Printing Preferences.</summary>
    public void Push()
    {
        if (!state.Prefs.SyncPrinterPreferences || PrinterName == null) return;
        var landscape = state.Plan.Landscape;
        var signature = Caps?.Choose(state.Settings, landscape).Signature ?? "";
        if (signature == pushedSignature) return;
        try
        {
            var queue = WindowsPrinter.FindQueue(PrinterName) ?? throw new InvalidOperationException("printer not found");
            queue.UserPrintTicket = WindowsPrinter.BuildTicket(queue, Caps, state.Settings, landscape);
            queue.Commit();
            pushedSignature = signature;
            lastPush = DateTime.UtcNow;
            pushFailed = false;
            Status = $"Printing Preferences updated {DateTime.Now:t}.";
        }
        catch (Exception e)
        {
            pushFailed = true;
            Status = $"Couldn't update the printer's Printing Preferences: {e.Message}";
        }
        Changed?.Invoke();
    }

    /// <summary>Saves a ticket confirmed in Canon's dialog as the printer's Printing Preferences.</summary>
    public void SaveAsPreferences(PrintQueue queue, PrintTicket ticket)
    {
        if (!state.Prefs.SyncPrinterPreferences) return;
        try
        {
            queue.UserPrintTicket = ticket;
            queue.Commit();
            lastPush = DateTime.UtcNow;
            pushedSignature = null;
        }
        catch (Exception e)
        {
            Status = $"Couldn't update the printer's Printing Preferences: {e.Message}";
            Changed?.Invoke();
        }
    }

    /// <summary>Takes what is set in the printer's Printing Preferences into PrintPrep.</summary>
    public void PullFromPrinter()
    {
        if (!state.Prefs.SyncPrinterPreferences || pushFailed || Caps == null || PrinterName == null) return;
        // Just after writing them ourselves there's nothing new to read.
        if (DateTime.UtcNow - lastPush < TimeSpan.FromSeconds(2)) return;
        try
        {
            var queue = WindowsPrinter.FindQueue(PrinterName);
            var ticket = queue?.UserPrintTicket;
            if (ticket == null) return;
            ApplyTicket(WindowsPrinter.TicketXml(ticket), takeOrientation: false);
        }
        catch (Exception)
        {
            // Reading the preferences is best effort.
        }
    }

    /// <summary>Takes the settings from a ticket (e.g. confirmed in Canon's dialog) into PrintPrep.</summary>
    public void ApplyTicket(string ticketXml, bool takeOrientation)
    {
        if (Caps == null) return;
        var next = Caps.Pull(state.Settings, ticketXml, state.Plan.Landscape, takeOrientation);
        if (next == state.Settings) return;
        pulling = true;
        try
        {
            state.Update(_ => next);
            pushedSignature = Caps.Choose(state.Settings, state.Plan.Landscape).Signature;
        }
        finally
        {
            pulling = false;
        }
    }

    /// <summary>Shows Canon's own settings window for the current job; true if the user clicked OK.</summary>
    public bool ShowDriverSettings(Window owner, out PrintQueue? queue, out PrintTicket? ticket)
    {
        queue = WindowsPrinter.FindQueue(PrinterName);
        ticket = null;
        if (queue == null) return false;
        var start = WindowsPrinter.BuildTicket(queue, Caps, state.Settings, state.Plan.Landscape);
        ticket = DriverDialog.Show(owner, queue.FullName, start);
        if (ticket == null) return false;
        SaveAsPreferences(queue, ticket);
        ApplyTicket(WindowsPrinter.TicketXml(ticket), takeOrientation: true);
        return true;
    }
}
