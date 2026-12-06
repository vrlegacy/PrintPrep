using System.Printing;
using System.Windows;
using System.Windows.Input;
using PrintPrep.App.Rendering;
using PrintPrep.Core;

namespace PrintPrep.App.Printing;

/// <summary>
/// The whole print flow: Canon's own Printing Preferences (filled in from PrintPrep) → pages at print
/// resolution → straight to Canon's driver. Two-sided jobs print the fronts, ask the user to flip the
/// stack (the G2010 can't print both sides itself), then the backs.
/// </summary>
public static class PrintJob
{
    public static async Task RunAsync(AppState state, Window owner, Action<string?> status)
    {
        if (state.Plan.Sheets.Count == 0) return;
        var driver = state.Driver;
        if (driver.PrinterName == null) driver.Load();

        PrintQueue? queue;
        PrintTicket? ticket;
        if (state.Prefs.ShowDriverDialog)
        {
            // Canon's window first; what the user confirms there comes back into PrintPrep (paper, quality, …).
            try
            {
                if (!driver.ShowDriverSettings(owner, out queue, out ticket)) return;
            }
            catch (Exception e)
            {
                MessageBox.Show(owner, $"Couldn't open the printer's settings: {e.Message}", "PrintPrep", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
        }
        else
        {
            queue = WindowsPrinter.FindQueue(driver.PrinterName);
            ticket = queue != null ? WindowsPrinter.BuildTicket(queue, driver.Caps, state.Settings, state.Plan.Landscape) : null;
        }
        if (queue == null || ticket == null)
        {
            MessageBox.Show(owner, "No printer found. Check the printer in Settings.", "PrintPrep", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // Settings may have changed in Canon's window, so lay out again.
        var plan = state.Plan;
        var s = state.Settings;
        if (plan.Sheets.Count == 0) return;
        var name = queue.FullName;

        var progress = new Progress<string>(m => status(m));
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            var blank = SheetRenderer.PageSize(plan.Sheets[0]);
            var two = plan.TwoSided;
            if (two == null)
            {
                var order = LayoutEngine.OneSidedOrder(plan, s);
                var doc = await state.Printer.BuildDocumentAsync(order, s, rotate180: false, blank, progress);
                status("Sending to the printer…");
                WindowsPrinter.Send(queue, ticket, doc, JobName(state, plan));
                status($"Sent {order.Count} page(s) to {name}.");
                return;
            }

            var byNumber = plan.Sheets.ToDictionary(x => x.Number);
            var fronts = two.Pass1.Select(n => byNumber[n]).ToList();
            var frontsDoc = await state.Printer.BuildDocumentAsync(fronts, s, rotate180: false, blank, progress);
            status("Sending the fronts…");
            WindowsPrinter.Send(queue, ticket, frontsDoc, JobName(state, plan) + " (fronts)");

            if (two.Pass2.Count == 0)
            {
                status("Sent. Only one page, so there are no backs.");
                return;
            }

            Mouse.OverrideCursor = null;
            var blankNote = two.BlankBackSheet is { } b
                ? $"\n\nOdd page count: put the whole stack back. Sheet {b} just passes through blank."
                : "";
            var flip = s.Duplex == Duplex.ShortEdge ? "short" : "long";
            var answer = MessageBox.Show(owner,
                $"The fronts are printing.\n\nWhen they have all come out, take the stack, flip it over on its {flip} edge " +
                $"and put it back in the rear tray.{blankNote}\n\nClick OK to print the backs.",
                "Flip the paper for the backs", MessageBoxButton.OKCancel, MessageBoxImage.Information);
            if (answer != MessageBoxResult.OK)
            {
                status("Backs cancelled. Only the fronts were printed.");
                return;
            }

            Mouse.OverrideCursor = Cursors.Wait;
            var backs = two.Pass2
                .Select(n => n == TwoSidedPlan.BlankBack ? new Sheet(TwoSidedPlan.BlankBack, plan.Sheets[0].PaperW, plan.Sheets[0].PaperH, []) : byNumber[n])
                .ToList();
            var backsDoc = await state.Printer.BuildDocumentAsync(backs, s, two.RotateBacks, blank, progress);
            status("Sending the backs…");
            WindowsPrinter.Send(queue, ticket, backsDoc, JobName(state, plan) + " (backs)");
            status($"Sent {fronts.Count} front(s) and {backs.Count} back(s) to {name}.");
        }
        catch (Exception e)
        {
            status(null);
            MessageBox.Show(owner, $"Printing failed: {e.Message}", "PrintPrep", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }
    }

    /// <summary>Prints the test page through Canon's driver (and Canon's window first, if that's turned on).</summary>
    public static void PrintTestPage(AppState state, Window owner, Action<string?> status)
    {
        var driver = state.Driver;
        if (driver.PrinterName == null) driver.Load();
        var queue = WindowsPrinter.FindQueue(driver.PrinterName);
        if (queue == null)
        {
            status("No printer found.");
            return;
        }
        try
        {
            var settings = new PrintSettings { Margin = MarginPreset.Default, Quality = Quality.Standard };
            var ticket = WindowsPrinter.BuildTicket(queue, driver.Caps, settings, landscape: false);
            if (state.Prefs.ShowDriverDialog)
            {
                ticket = DriverDialog.Show(owner, queue.FullName, ticket);
                if (ticket == null) return;
            }
            var doc = new System.Windows.Documents.FixedDocument();
            doc.DocumentPaginator.PageSize = TestPage.A4;
            doc.Pages.Add(WindowsPrinter.PageOf(TestPage.Draw($"{queue.FullName} ({WindowsPrinter.DriverName(queue)})"), TestPage.A4, rotate180: false));
            WindowsPrinter.Send(queue, ticket, doc, "PrintPrep test page");
            status($"Test page sent to {queue.FullName}.");
        }
        catch (Exception e)
        {
            status($"Test page failed: {e.Message}");
        }
    }

    private static string JobName(AppState state, PrintPlan plan) =>
        state.Items.Count == 1 ? $"PrintPrep – {state.Items[0].Name}" : $"PrintPrep – {plan.Sheets.Count} pages";
}
