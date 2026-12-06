using System.Windows;
using System.Windows.Input;
using PrintPrep.App.Rendering;
using PrintPrep.Core;

namespace PrintPrep.App.Printing;

/// <summary>
/// The whole print flow: Windows print dialog → pages at print resolution → the driver. Two-sided jobs
/// print the fronts, ask the user to flip the stack (the G2010 can't print both sides itself), then the backs.
/// </summary>
public static class PrintJob
{
    public static async Task RunAsync(AppState state, Window owner, Action<string?> status)
    {
        var plan = state.Plan;
        var s = state.Settings;
        if (plan.Sheets.Count == 0) return;

        var printerName = WindowsPrinter.PreferredPrinter(state.Prefs.PrinterName);
        var dialog = WindowsPrinter.AskPrinter(printerName, s, plan.Landscape);
        if (dialog == null) return;
        var chosen = SafeName(dialog);
        if (chosen != null && chosen != state.Prefs.PrinterName) state.UpdatePrefs(p => p with { PrinterName = chosen });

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
                WindowsPrinter.Send(dialog, doc, JobName(state, plan));
                status($"Sent {order.Count} page(s) to {chosen ?? "the printer"}.");
                return;
            }

            var byNumber = plan.Sheets.ToDictionary(x => x.Number);
            var fronts = two.Pass1.Select(n => byNumber[n]).ToList();
            var frontsDoc = await state.Printer.BuildDocumentAsync(fronts, s, rotate180: false, blank, progress);
            status("Sending the fronts…");
            WindowsPrinter.Send(dialog, frontsDoc, JobName(state, plan) + " (fronts)");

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
                $"and put it back in the rear tray, printed side as the G2010 needs it.{blankNote}\n\nClick OK to print the backs.",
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
            WindowsPrinter.Send(dialog, backsDoc, JobName(state, plan) + " (backs)");
            status($"Sent {fronts.Count} front(s) and {backs.Count} back(s).");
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

    /// <summary>Prints the test page through the dialog, so it goes through the chosen driver.</summary>
    public static void PrintTestPage(AppState state, Action<string?> status)
    {
        var printerName = WindowsPrinter.PreferredPrinter(state.Prefs.PrinterName);
        var settings = new PrintSettings { Margin = MarginPreset.Default, Quality = Quality.Standard };
        var dialog = WindowsPrinter.AskPrinter(printerName, settings, landscape: false);
        if (dialog == null) return;
        var name = SafeName(dialog) ?? "the printer";
        try
        {
            var doc = new System.Windows.Documents.FixedDocument();
            doc.DocumentPaginator.PageSize = TestPage.A4;
            doc.Pages.Add(WindowsPrinter.PageOf(TestPage.Draw(name), TestPage.A4, rotate180: false));
            WindowsPrinter.Send(dialog, doc, "PrintPrep test page");
            status($"Test page sent to {name}.");
        }
        catch (Exception e)
        {
            status($"Test page failed: {e.Message}");
        }
    }

    private static string? SafeName(System.Windows.Controls.PrintDialog dialog)
    {
        try
        {
            return dialog.PrintQueue?.FullName;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string JobName(AppState state, PrintPlan plan) =>
        state.Items.Count == 1 ? $"PrintPrep – {state.Items[0].Name}" : $"PrintPrep – {plan.Sheets.Count} pages";
}
