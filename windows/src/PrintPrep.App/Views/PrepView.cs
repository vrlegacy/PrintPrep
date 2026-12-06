using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PrintPrep.App.Printing;
using PrintPrep.App.Rendering;
using PrintPrep.Core;

namespace PrintPrep.App.Views;

/// <summary>
/// Screen 2, print prep: the live preview of the current sheet on the left, the print options on
/// the right (the Android editor's tabs), and the Print button.
/// </summary>
public sealed class PrepView : UserControl
{
    private const int PreviewDpi = 110;

    private readonly AppState state;
    private readonly IReadOnlyList<(string Title, Form Form)> panels;
    private readonly SheetImage sheetImage = new();
    private readonly Viewbox sheetBox;
    private readonly TextBlock summary = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock emptyText = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, FontSize = 14, MaxWidth = 360,
    };
    private readonly TextBlock pageLabel = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 12, 0) };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 0, 0, 8) };
    private readonly Button prev = new() { Content = "◀", Width = 40 };
    private readonly Button next = new() { Content = "▶", Width = 40 };
    private readonly Button printButton = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Button previewButton = new() { Content = "Full preview", Margin = new Thickness(16, 0, 0, 0) };
    private readonly DispatcherTimer renderTimer = new() { Interval = TimeSpan.FromMilliseconds(90) };

    private int current;
    private bool dirty = true;
    private bool printing;

    public PrepView(AppState state)
    {
        this.state = state;
        panels = SettingsPanels.Build(state);
        printButton.Style = (Style)Application.Current.FindResource("Primary");
        status.Foreground = Form.MutedBrush;
        emptyText.Foreground = Form.MutedBrush;
        sheetBox = new Viewbox { Stretch = Stretch.Uniform, Child = sheetImage, Margin = new Thickness(36, 20, 36, 20) };

        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(440) });

        // Left: preview.
        var left = new DockPanel { Background = (Brush)Application.Current.FindResource("Canvas") };
        var top = new DockPanel { Margin = new Thickness(20, 14, 20, 0) };
        var add = new Button { Content = "Add photos or PDFs…" };
        add.Click += async (_, _) => await MediaView.PickAndAddAsync(state, Owner);
        DockPanel.SetDock(add, Dock.Right);
        top.Children.Add(add);
        top.Children.Add(summary);
        DockPanel.SetDock(top, Dock.Top);
        left.Children.Add(top);

        var pager = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 14) };
        pager.Children.Add(prev);
        pager.Children.Add(pageLabel);
        pager.Children.Add(next);
        pager.Children.Add(previewButton);
        DockPanel.SetDock(pager, Dock.Bottom);
        left.Children.Add(pager);

        var stage = new Grid();
        stage.Children.Add(sheetBox);
        stage.Children.Add(emptyText);
        left.Children.Add(stage);
        Grid.SetColumn(left, 0);
        root.Children.Add(left);

        // Right: options and Print.
        var right = new DockPanel();
        var rightBorder = new Border
        {
            BorderBrush = (Brush)Application.Current.FindResource("Line"), BorderThickness = new Thickness(1, 0, 0, 0), Child = right,
        };
        var actions = new StackPanel { Margin = new Thickness(18, 10, 18, 16) };
        actions.Children.Add(status);
        var canon = new Button
        {
            Content = "Canon printer settings…", HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 8),
            ToolTip = "Open Canon's own Printing Preferences, filled in from PrintPrep. What you choose there comes back here.",
        };
        canon.Click += (_, _) => OpenCanonSettings();
        actions.Children.Add(canon);
        actions.Children.Add(printButton);
        var actionsBorder = new Border
        {
            BorderBrush = (Brush)Application.Current.FindResource("Line"), BorderThickness = new Thickness(0, 1, 0, 0), Child = actions,
        };
        DockPanel.SetDock(actionsBorder, Dock.Bottom);
        right.Children.Add(actionsBorder);

        var tabs = new TabControl { BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 8, 0, 0) };
        foreach (var (title, form) in panels)
        {
            tabs.Items.Add(new TabItem
            {
                Header = title,
                Content = new ScrollViewer { Content = form.Panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            });
        }
        right.Children.Add(tabs);
        Grid.SetColumn(rightBorder, 1);
        root.Children.Add(rightBorder);
        Content = root;

        prev.Click += (_, _) => Go(-1);
        next.Click += (_, _) => Go(+1);
        previewButton.Click += (_, _) => state.Navigate(Screen.Preview);
        printButton.Click += async (_, _) => await PrintAsync();
        renderTimer.Tick += (_, _) => Render();
        Focusable = true;
        KeyDown += (_, e) =>
        {
            if (e.OriginalSource is TextBox) return;
            if (e.Key == Key.PageUp) Go(-1);
            else if (e.Key == Key.PageDown) Go(+1);
        };

        state.ItemsChanged += OnChanged;
        state.SettingsChanged += OnChanged;
        state.Driver.Changed += OnChanged;
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && dirty) OnChanged();
        };
        OnChanged();
    }

    private Window Owner => Window.GetWindow(this) ?? Application.Current.MainWindow;

    private void OnChanged()
    {
        if (!IsVisible)
        {
            dirty = true;
            return;
        }
        dirty = false;
        foreach (var (_, form) in panels) form.Refresh();
        UpdateChrome();
        renderTimer.Stop();
        renderTimer.Start();
    }

    private void UpdateChrome()
    {
        var plan = state.Plan;
        current = plan.Sheets.Count == 0 ? 0 : Math.Clamp(current, 0, plan.Sheets.Count - 1);
        summary.Text = Summary(plan, state.Items.Count);
        pageLabel.Text = plan.Sheets.Count == 0 ? "No pages" : $"Page {current + 1} of {plan.Sheets.Count}";
        prev.IsEnabled = current > 0;
        next.IsEnabled = current < plan.Sheets.Count - 1;
        previewButton.IsEnabled = plan.Sheets.Count > 0;
        printButton.Content = plan.Sheets.Count == 0 ? "Print" : $"Print · {plan.PaperCount} sheet(s)";
        printButton.IsEnabled = plan.Sheets.Count > 0 && !state.Importing && !printing;

        var empty = plan.Sheets.Count == 0;
        sheetBox.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        emptyText.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        emptyText.Text = state.Importing ? "Opening files…"
            : state.Items.Count == 0 ? "Nothing to print yet. Add photos or PDFs on the Media screen, or with the button above."
            : plan.RangeError ?? "No pages selected.";
        if (!empty)
        {
            var size = SheetRenderer.PageSize(plan.Sheets[current]);
            sheetImage.Width = size.Width;
            sheetImage.Height = size.Height;
        }
    }

    private void Go(int delta)
    {
        var count = state.Plan.Sheets.Count;
        var target = Math.Clamp(current + delta, 0, Math.Max(0, count - 1));
        if (target == current) return;
        current = target;
        UpdateChrome();
        Render();
    }

    private async void Render()
    {
        renderTimer.Stop();
        var plan = state.Plan;
        if (plan.Sheets.Count == 0)
        {
            sheetImage.Clear();
            return;
        }
        try
        {
            await sheetImage.ShowAsync(state, plan.Sheets[Math.Clamp(current, 0, plan.Sheets.Count - 1)], state.Settings, PreviewDpi);
        }
        catch (Exception e)
        {
            status.Text = $"Preview failed: {e.Message}";
        }
    }

    private void OpenCanonSettings()
    {
        try
        {
            if (state.Driver.ShowDriverSettings(Owner, out var queue, out _) && queue != null)
            {
                status.Text = $"Using the settings from {queue.FullName}'s Printing Preferences.";
            }
        }
        catch (Exception e)
        {
            status.Text = $"Couldn't open the printer's settings: {e.Message}";
        }
    }

    private async Task PrintAsync()
    {
        if (printing) return;
        printing = true;
        UpdateChrome();
        try
        {
            await PrintJob.RunAsync(state, Owner, m => status.Text = m ?? "");
        }
        finally
        {
            printing = false;
            UpdateChrome();
        }
    }

    public static string Summary(PrintPlan plan, int itemCount)
    {
        var paper = plan.TwoSided != null ? $" on {plan.PaperCount} sheet(s), two-sided" : "";
        return $"{itemCount} item(s) · {plan.Sheets.Count} page(s){paper} · {(plan.Landscape ? "landscape" : "portrait")}";
    }
}
