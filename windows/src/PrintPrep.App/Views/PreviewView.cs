using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PrintPrep.App.Printing;
using PrintPrep.App.Rendering;
using PrintPrep.Core;

namespace PrintPrep.App.Views;

/// <summary>
/// Screen 3, preview: one full page at a time, large, at a sharper resolution than the print-prep
/// preview, with zoom and the order pages will print in.
/// </summary>
public sealed class PreviewView : UserControl
{
    private const int PreviewDpi = 160;

    private readonly AppState state;
    private readonly SheetImage sheetImage = new() { Margin = new Thickness(32) };
    private readonly ScrollViewer scroller = new()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
    };
    private readonly ListBox pageList = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    private readonly TextBlock title = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock emptyText = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontSize = 14 };
    private readonly TextBlock status = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 12, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock zoomText = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 48, TextAlignment = TextAlignment.Center };
    private readonly Button printButton = new() { Content = "Print" };

    private enum ZoomMode { FitPage, FitWidth, Fixed }

    private ZoomMode zoomMode = ZoomMode.FitPage;
    private double zoom = 1;
    private int current;
    private bool dirty = true;
    private bool fillingList;
    private bool printing;

    public PreviewView(AppState state)
    {
        this.state = state;
        printButton.Style = (Style)Application.Current.FindResource("Primary");
        emptyText.Foreground = Form.MutedBrush;
        status.Foreground = Form.MutedBrush;

        var root = new DockPanel();

        var bar = new DockPanel { Margin = new Thickness(16, 10, 16, 10) };
        var back = new Button { Content = "←  Print prep" };
        back.Click += (_, _) => state.Navigate(Screen.Prep);
        DockPanel.SetDock(back, Dock.Left);
        bar.Children.Add(back);
        DockPanel.SetDock(printButton, Dock.Right);
        bar.Children.Add(printButton);
        var zoomBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 12, 0) };
        zoomBar.Children.Add(ZoomButton("Fit page", () => SetZoom(ZoomMode.FitPage)));
        zoomBar.Children.Add(ZoomButton("Fit width", () => SetZoom(ZoomMode.FitWidth)));
        zoomBar.Children.Add(ZoomButton("100%", () => SetZoom(ZoomMode.Fixed, 1)));
        zoomBar.Children.Add(ZoomButton("−", () => SetZoom(ZoomMode.Fixed, zoom / 1.25)));
        zoomBar.Children.Add(zoomText);
        zoomBar.Children.Add(ZoomButton("+", () => SetZoom(ZoomMode.Fixed, zoom * 1.25)));
        DockPanel.SetDock(zoomBar, Dock.Right);
        bar.Children.Add(zoomBar);
        var titles = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 0, 0, 0) };
        titles.Children.Add(title);
        titles.Children.Add(status);
        bar.Children.Add(titles);
        var barBorder = new Border
        {
            Child = bar, BorderBrush = (Brush)Application.Current.FindResource("Line"), BorderThickness = new Thickness(0, 0, 0, 1),
        };
        DockPanel.SetDock(barBorder, Dock.Top);
        root.Children.Add(barBorder);

        var side = new DockPanel { Width = 200 };
        side.Children.Add(pageList);
        var sideBorder = new Border
        {
            Child = side, BorderBrush = (Brush)Application.Current.FindResource("Line"), BorderThickness = new Thickness(0, 0, 1, 0),
        };
        DockPanel.SetDock(sideBorder, Dock.Left);
        root.Children.Add(sideBorder);

        var stageGrid = new Grid();
        sheetImage.HorizontalAlignment = HorizontalAlignment.Center;
        sheetImage.VerticalAlignment = VerticalAlignment.Center;
        scroller.Content = sheetImage;
        stageGrid.Children.Add(scroller);
        stageGrid.Children.Add(emptyText);
        var stage = new Border { Background = (Brush)Application.Current.FindResource("Canvas"), Child = stageGrid };
        root.Children.Add(stage);
        Content = root;

        pageList.SelectionChanged += (_, _) =>
        {
            if (fillingList || pageList.SelectedIndex < 0) return;
            current = pageList.SelectedIndex;
            ShowPage();
        };
        printButton.Click += async (_, _) => await PrintAsync();
        scroller.SizeChanged += (_, _) =>
        {
            if (zoomMode != ZoomMode.Fixed) ApplyZoom();
        };
        Focusable = true;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key is Key.Left or Key.PageUp) Go(-1);
            else if (e.Key is Key.Right or Key.PageDown) Go(+1);
            else return;
            e.Handled = true;
        };

        state.ItemsChanged += OnChanged;
        state.SettingsChanged += OnChanged;
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) return;
            if (dirty) OnChanged();
            Focus();
        };
    }

    private Window Owner => Window.GetWindow(this) ?? Application.Current.MainWindow;

    private static Button ZoomButton(string text, Action onClick)
    {
        var b = new Button { Content = text, Margin = new Thickness(0, 0, 4, 0), Padding = new Thickness(10, 4, 10, 4) };
        b.Click += (_, _) => onClick();
        return b;
    }

    private void OnChanged()
    {
        if (!IsVisible)
        {
            dirty = true;
            return;
        }
        dirty = false;
        var plan = state.Plan;
        current = plan.Sheets.Count == 0 ? 0 : Math.Clamp(current, 0, plan.Sheets.Count - 1);
        title.Text = plan.Sheets.Count == 0 ? "Preview" : PrepView.Summary(plan, state.Items.Count);
        printButton.Content = plan.Sheets.Count == 0 ? "Print" : $"Print · {plan.PaperCount} sheet(s)";
        printButton.IsEnabled = plan.Sheets.Count > 0 && !printing;

        fillingList = true;
        pageList.Items.Clear();
        foreach (var label in PageLabels(plan, state.Settings)) pageList.Items.Add(new ListBoxItem { Content = label, Padding = new Thickness(14, 8, 14, 8) });
        pageList.SelectedIndex = plan.Sheets.Count == 0 ? -1 : current;
        fillingList = false;

        ShowPage();
    }

    /// <summary>"Page 3 · front, 2nd to print"-style labels, so the print order is visible.</summary>
    private static IEnumerable<string> PageLabels(PrintPlan plan, PrintSettings s)
    {
        if (plan.TwoSided is { } t)
        {
            foreach (var sheet in plan.Sheets)
            {
                var front = t.Pass1.Contains(sheet.Number);
                var pos = front ? t.Pass1.ToList().IndexOf(sheet.Number) + 1 : t.Pass2.ToList().IndexOf(sheet.Number) + 1;
                yield return $"Page {sheet.Number} · {(front ? "front" : "back")}, #{pos} in pass {(front ? 1 : 2)}";
            }
            yield break;
        }
        var order = LayoutEngine.OneSidedOrder(plan, s).Select(x => x.Number).ToList();
        foreach (var sheet in plan.Sheets)
            yield return $"Page {sheet.Number} · prints #{order.IndexOf(sheet.Number) + 1}";
    }

    private void Go(int delta)
    {
        var count = state.Plan.Sheets.Count;
        var target = Math.Clamp(current + delta, 0, Math.Max(0, count - 1));
        if (target == current) return;
        current = target;
        pageList.SelectedIndex = current;
    }

    private async void ShowPage()
    {
        var plan = state.Plan;
        if (plan.Sheets.Count == 0)
        {
            sheetImage.Clear();
            sheetImage.Visibility = Visibility.Collapsed;
            emptyText.Visibility = Visibility.Visible;
            emptyText.Text = state.Items.Count == 0 ? "Nothing to preview yet. Add photos or PDFs on the Media screen." : plan.RangeError ?? "No pages selected.";
            return;
        }
        sheetImage.Visibility = Visibility.Visible;
        emptyText.Visibility = Visibility.Collapsed;
        ApplyZoom();
        pageList.ScrollIntoView(pageList.SelectedItem);
        try
        {
            await sheetImage.ShowAsync(state, plan.Sheets[current], state.Settings, PreviewDpi);
        }
        catch (Exception e)
        {
            status.Text = $"Preview failed: {e.Message}";
        }
    }

    private void SetZoom(ZoomMode mode, double value = 1)
    {
        zoomMode = mode;
        if (mode == ZoomMode.Fixed) zoom = Math.Clamp(value, 0.1, 4);
        ApplyZoom();
    }

    private void ApplyZoom()
    {
        var plan = state.Plan;
        if (plan.Sheets.Count == 0) return;
        var size = SheetRenderer.PageSize(plan.Sheets[current]);
        var availW = Math.Max(100, scroller.ActualWidth - 2 * 32 - 20);
        var availH = Math.Max(100, scroller.ActualHeight - 2 * 32);
        zoom = zoomMode switch
        {
            ZoomMode.FitPage => Math.Min(availW / size.Width, availH / size.Height),
            ZoomMode.FitWidth => availW / size.Width,
            _ => zoom,
        };
        sheetImage.Width = size.Width * zoom;
        sheetImage.Height = size.Height * zoom;
        zoomText.Text = $"{zoom * 100:0}%";
    }

    private async Task PrintAsync()
    {
        if (printing) return;
        printing = true;
        printButton.IsEnabled = false;
        try
        {
            await PrintJob.RunAsync(state, Owner, m => status.Text = m ?? "");
        }
        finally
        {
            printing = false;
            printButton.IsEnabled = state.Plan.Sheets.Count > 0;
        }
    }
}
