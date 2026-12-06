using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using PrintPrep.Core;
using PrintPrep.Core.Storage;

namespace PrintPrep.App.Views;

/// <summary>
/// Screen 1, media: pick photos and PDFs from the PC (button or drag and drop), see them in job
/// order, and turn, reorder, repeat or remove them. Each PDF page is its own item.
/// </summary>
public sealed class MediaView : UserControl
{
    private const int ThumbPx = 320;

    private readonly AppState state;
    private readonly WrapPanel tiles = new() { Margin = new Thickness(20, 8, 20, 20) };
    private readonly Border dropZone;
    private readonly TextBlock countText = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
    private readonly Button clear = new() { Content = "Clear all", Margin = new Thickness(8, 0, 0, 0) };
    private readonly Button nextButton = new() { Content = "Next: print prep  →" };
    private bool dirty = true;

    public MediaView(AppState state)
    {
        this.state = state;
        countText.Foreground = Form.MutedBrush;
        nextButton.Style = (Style)Application.Current.FindResource("Primary");

        var root = new DockPanel { AllowDrop = true, Background = Brushes.White };

        var header = new StackPanel { Margin = new Thickness(24, 20, 24, 8) };
        header.Children.Add(new TextBlock { Text = "Media", FontSize = 22, FontWeight = FontWeights.SemiBold });
        header.Children.Add(new TextBlock
        {
            Text = "Add the photos and PDFs to print, from this PC or from the shared library (the same one as on the phone). " +
                   "They are read at full quality and never changed.",
            Foreground = Form.MutedBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 12),
        });
        var bar = new DockPanel();
        DockPanel.SetDock(nextButton, Dock.Right);
        bar.Children.Add(nextButton);
        var add = new Button { Content = "Add photos and PDFs…", Style = (Style)Application.Current.FindResource("Primary") };
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(add);
        var fromLibrary = new Button { Content = "From shared library…", Margin = new Thickness(8, 0, 0, 0) };
        fromLibrary.Click += (_, _) => state.Navigate(Screen.Library);
        left.Children.Add(fromLibrary);
        left.Children.Add(clear);
        left.Children.Add(countText);
        bar.Children.Add(left);
        header.Children.Add(bar);
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        dropZone = new Border
        {
            BorderBrush = (Brush)Application.Current.FindResource("Line"), BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(12), Margin = new Thickness(24, 12, 24, 24), Background = (Brush)Application.Current.FindResource("Canvas"),
            Child = new TextBlock
            {
                Text = "Drag photos and PDFs here\nor click “Add photos and PDFs…” or “From shared library…”",
                TextAlignment = TextAlignment.Center, FontSize = 16, Foreground = Form.MutedBrush,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };
        var body = new Grid();
        body.Children.Add(new ScrollViewer { Content = tiles, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        body.Children.Add(dropZone);
        root.Children.Add(body);
        Content = root;

        add.Click += async (_, _) => await PickAndAddAsync(state, Owner);
        clear.Click += (_, _) =>
        {
            if (MessageBox.Show(Owner, "Remove all media from this job? Your files are not touched.", "Clear all",
                    MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
            {
                state.ClearItems();
            }
        };
        nextButton.Click += (_, _) => state.Navigate(Screen.Prep);
        root.DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        root.Drop += async (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) await AddAsync(state, Owner, ExpandFolders(paths));
        };

        state.ItemsChanged += OnItemsChanged;
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && dirty) OnItemsChanged();
        };
    }

    private Window Owner => Window.GetWindow(this) ?? Application.Current.MainWindow;

    /// <summary>Opens the file picker and adds what the user chose. Used by the print-prep screen too.</summary>
    public static async Task PickAndAddAsync(AppState state, Window owner)
    {
        var images = string.Join(";", MediaTypes.ImageExtensions.Select(e => "*" + e));
        var dialog = new OpenFileDialog
        {
            Title = "Add photos and PDFs",
            Multiselect = true,
            Filter = $"Photos and PDFs|{images};*.pdf|Photos|{images}|PDF documents|*.pdf|All files|*.*",
        };
        if (dialog.ShowDialog(owner) == true) await AddAsync(state, owner, dialog.FileNames);
    }

    private static async Task AddAsync(AppState state, Window owner, IEnumerable<string> paths)
    {
        var problems = await state.AddFilesAsync(paths);
        if (problems.Count > 0)
        {
            MessageBox.Show(owner, "These couldn't be added:\n\n" + string.Join("\n", problems.Take(15)) +
                (problems.Count > 15 ? $"\n…and {problems.Count - 15} more" : ""),
                "PrintPrep", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    /// <summary>A dropped folder adds the photos and PDFs directly inside it.</summary>
    private static IEnumerable<string> ExpandFolders(IEnumerable<string> paths)
    {
        foreach (var p in paths)
        {
            if (Directory.Exists(p))
            {
                foreach (var f in Directory.EnumerateFiles(p).Where(f => MediaTypes.KindOf(f) != null).Order(StringComparer.OrdinalIgnoreCase))
                    yield return f;
            }
            else yield return p;
        }
    }

    private void OnItemsChanged()
    {
        if (!IsVisible)
        {
            dirty = true;
            return;
        }
        dirty = false;
        var items = state.Items;
        dropZone.Visibility = items.Count == 0 && !state.Importing ? Visibility.Visible : Visibility.Collapsed;
        countText.Text = state.Importing ? "Opening files…" : items.Count == 0 ? "" : $"{items.Count} item(s)";
        clear.IsEnabled = items.Count > 0;
        nextButton.IsEnabled = items.Count > 0;
        tiles.Children.Clear();
        for (var i = 0; i < items.Count; i++) tiles.Children.Add(Tile(items[i], i + 1, items.Count));
    }

    private FrameworkElement Tile(JobItem item, int number, int total)
    {
        var thumb = new Image { Stretch = Stretch.Uniform, Width = 150, Height = 150 };
        if (item.Edit.Rotation % 360 != 0) thumb.LayoutTransform = new RotateTransform(item.Edit.Rotation);
        _ = LoadThumbAsync(thumb, item);

        var name = new TextBlock
        {
            Text = $"{number}. {item.Name}", TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 6, 0, 0),
            ToolTip = item.Source,
        };
        var copies = new TextBlock
        {
            Text = item.Edit.Copies == 1 ? "1 copy" : $"{item.Edit.Copies} copies",
            VerticalAlignment = VerticalAlignment.Center, MinWidth = 54, TextAlignment = TextAlignment.Center, FontSize = 12,
        };

        var tools = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        tools.Children.Add(Small("−", "Fewer copies", item.Edit.Copies > 1,
            () => state.EditItem(item.Id, e => e with { Copies = Math.Max(1, e.Copies - 1) })));
        tools.Children.Add(copies);
        tools.Children.Add(Small("+", "More copies", item.Edit.Copies < 99,
            () => state.EditItem(item.Id, e => e with { Copies = Math.Min(99, e.Copies + 1) })));
        var tools2 = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        tools2.Children.Add(Small("↻", "Turn 90°", true,
            () => state.EditItem(item.Id, e => e with { Rotation = (e.Rotation + 90) % 360, ManualRotation = true })));
        tools2.Children.Add(Small("◀", "Move earlier", number > 1, () => state.MoveItem(item.Id, -1)));
        tools2.Children.Add(Small("▶", "Move later", number < total, () => state.MoveItem(item.Id, +1)));
        tools2.Children.Add(Small("✕", "Remove from the job", true, () => state.RemoveItem(item.Id)));

        var panel = new StackPanel();
        panel.Children.Add(new Border { Height = 150, Background = (Brush)Application.Current.FindResource("Canvas"), Child = thumb });
        panel.Children.Add(name);
        panel.Children.Add(tools);
        panel.Children.Add(tools2);
        return new Border
        {
            Width = 176, Padding = new Thickness(12), Margin = new Thickness(0, 0, 12, 12), CornerRadius = new CornerRadius(8),
            BorderBrush = (Brush)Application.Current.FindResource("Line"), BorderThickness = new Thickness(1), Child = panel,
        };
    }

    private static Button Small(string text, string tip, bool enabled, Action onClick)
    {
        var b = new Button
        {
            Content = text, ToolTip = tip, IsEnabled = enabled, Width = 34, MinHeight = 28, Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 4, 0),
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    private async Task LoadThumbAsync(Image target, JobItem item)
    {
        BitmapSource? bmp = null;
        try
        {
            bmp = await state.Decoder.LoadAsync(item, ThumbPx);
        }
        catch (Exception)
        {
            // Leave the tile without a picture.
        }
        target.Source = bmp;
    }
}
