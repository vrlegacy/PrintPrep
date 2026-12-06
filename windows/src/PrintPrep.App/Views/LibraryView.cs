using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using PrintPrep.App.Library;
using PrintPrep.Core.Storage;

namespace PrintPrep.App.Views;

/// <summary>
/// The shared library: photos and PDFs kept at original quality in the user's Google Drive, the same
/// on the phone and this PC. Sign in once; then pick files to add to the job, upload from this PC
/// (button or drag and drop) or remove files from the library.
/// </summary>
public sealed class LibraryView : UserControl
{
    private readonly AppState state;
    private readonly SharedLibrary library;
    private readonly HashSet<string> selected = [];
    private readonly WrapPanel tiles = new() { Margin = new Thickness(20, 8, 20, 20) };
    private readonly StackPanel signedOutPanel = new() { Margin = new Thickness(24, 8, 24, 24), MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly DockPanel readyBar = new() { Margin = new Thickness(24, 0, 24, 4) };
    private readonly TextBlock account = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(24, 4, 24, 4) };
    private readonly Button addToJob = new() { Content = "Add to job" };
    private readonly Button remove = new() { Content = "Remove from library", Margin = new Thickness(8, 0, 0, 0) };
    private readonly Button selectAll = new() { Content = "Select all", Margin = new Thickness(8, 0, 0, 0) };
    private readonly ScrollViewer tileScroll;
    private readonly StackPanel actions = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(24, 10, 24, 0) };
    private readonly CheckBox autoSave = new()
    {
        Content = "Also save photos and PDFs I add to a job from this PC here", Margin = new Thickness(24, 4, 24, 8),
    };
    private IReadOnlyList<LibraryFile>? shownFiles;

    public LibraryView(AppState state)
    {
        this.state = state;
        library = state.Library;
        addToJob.Style = (Style)Application.Current.FindResource("Primary");
        status.Foreground = Form.MutedBrush;

        var root = new DockPanel { AllowDrop = true, Background = Brushes.White };
        var header = new StackPanel { Margin = new Thickness(24, 20, 24, 8) };
        header.Children.Add(new TextBlock { Text = "Shared library", FontSize = 22, FontWeight = FontWeights.SemiBold });
        header.Children.Add(new TextBlock
        {
            Text = "One library for the phone and this PC: photos and PDFs kept at original quality in your Google Drive, " +
                   "in a folder called “PrintPrep Library”. Sign in with the same Google account in both apps.",
            Foreground = Form.MutedBrush, TextWrapping = TextWrapping.Wrap,
        });
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        // Signed in: who, and the actions.
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(Plain("Refresh", () => _ = library.RefreshAsync()));
        right.Children.Add(Plain("Upload from this PC…", () => _ = PickAndUploadAsync()));
        right.Children.Add(Plain("Sign out", () => _ = SignOutAsync()));
        DockPanel.SetDock(right, Dock.Right);
        readyBar.Children.Add(right);
        readyBar.Children.Add(account);
        DockPanel.SetDock(readyBar, Dock.Top);
        root.Children.Add(readyBar);

        actions.Children.Add(addToJob);
        actions.Children.Add(selectAll);
        actions.Children.Add(remove);
        DockPanel.SetDock(actions, Dock.Top);
        root.Children.Add(actions);
        DockPanel.SetDock(autoSave, Dock.Top);
        root.Children.Add(autoSave);
        DockPanel.SetDock(status, Dock.Top);
        root.Children.Add(status);

        DockPanel.SetDock(signedOutPanel, Dock.Top);
        root.Children.Add(signedOutPanel);

        tileScroll = new ScrollViewer { Content = tiles, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        root.Children.Add(tileScroll);
        Content = root;

        addToJob.Click += async (_, _) => await AddSelectedToJobAsync();
        selectAll.Click += (_, _) =>
        {
            if (selected.Count == library.Files.Count) selected.Clear();
            else foreach (var f in library.Files) selected.Add(f.Id);
            ShowTiles(force: true);
        };
        remove.Click += async (_, _) => await RemoveSelectedAsync();
        autoSave.Checked += (_, _) => state.UpdatePrefs(p => p with { SaveAddedToLibrary = true });
        autoSave.Unchecked += (_, _) => state.UpdatePrefs(p => p with { SaveAddedToLibrary = false });

        root.DragOver += (_, e) =>
        {
            e.Effects = library.Ready && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        root.Drop += async (_, e) =>
        {
            if (library.Ready && e.Data.GetData(DataFormats.FileDrop) is string[] paths) await UploadAsync(paths);
        };

        library.Changed += () =>
        {
            if (IsVisible) Refresh();
        };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) Refresh();
        };
    }

    private Window Owner => Window.GetWindow(this) ?? Application.Current.MainWindow;

    private static Button Plain(string text, Action onClick)
    {
        var b = new Button { Content = text, Margin = new Thickness(8, 0, 0, 0) };
        b.Click += (_, _) => onClick();
        return b;
    }

    private void Refresh()
    {
        var ready = library.Ready;
        readyBar.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        actions.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        autoSave.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        tileScroll.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        signedOutPanel.Visibility = ready ? Visibility.Collapsed : Visibility.Visible;
        autoSave.IsChecked = state.Prefs.SaveAddedToLibrary;

        account.Text = library.Email != null ? $"Signed in as {library.Email}" : "Signed in to Google Drive";
        selected.IntersectWith(library.Files.Select(f => f.Id));
        var notes = new List<string>();
        if (ready)
        {
            if (library.Loading) notes.Add("Loading…");
            else notes.Add(library.Files.Count == 0
                ? "The library is empty. Upload photos and PDFs from this PC (or drag them here), or add them from the phone."
                : $"{library.Files.Count} file(s). Click to select; double-click to add one to the job.");
            if (library.Uploading > 0) notes.Add($"Uploading {library.Uploading} file(s)…");
        }
        if (library.Message != null) notes.Add(library.Message);
        status.Text = string.Join("   ·   ", notes);
        status.Visibility = notes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateSelectionButtons();

        ShowSignedOut();
        if (ready) ShowTiles(force: false);
    }

    private void UpdateSelectionButtons()
    {
        addToJob.IsEnabled = selected.Count > 0;
        addToJob.Content = selected.Count > 1 ? $"Add {selected.Count} to job" : "Add to job";
        remove.IsEnabled = selected.Count > 0;
        selectAll.IsEnabled = library.Files.Count > 0;
        selectAll.Content = library.Files.Count > 0 && selected.Count == library.Files.Count ? "Select none" : "Select all";
    }

    private void ShowSignedOut()
    {
        signedOutPanel.Children.Clear();
        switch (library.Status)
        {
            case LibraryStatus.NotSetUp:
                signedOutPanel.Children.Add(Para(
                    "This copy of PrintPrep was built without Google sign-in, so the shared library is off. " +
                    "The repository's SHARED-LIBRARY.md explains the one-time setup (a Google Cloud project and two repository secrets); " +
                    "builds made after that have it."));
                break;
            case LibraryStatus.SignedOut:
                signedOutPanel.Children.Add(Para(
                    "Sign in with your Google account. PrintPrep only sees the files it puts in its own folder, nothing else in your Drive. " +
                    "Use the same account in the Android app to see the same library there."));
                var signIn = new Button { Content = "Sign in with Google", Style = (Style)Application.Current.FindResource("Primary"), HorizontalAlignment = HorizontalAlignment.Left };
                signIn.Click += (_, _) => _ = library.SignInAsync();
                signedOutPanel.Children.Add(signIn);
                break;
            case LibraryStatus.SigningIn:
                signedOutPanel.Children.Add(Para("Your browser has opened Google's sign-in page. Choose your account and allow access, then come back here."));
                var cancel = new Button { Content = "Cancel", HorizontalAlignment = HorizontalAlignment.Left };
                cancel.Click += (_, _) => library.CancelSignIn();
                signedOutPanel.Children.Add(cancel);
                break;
        }
    }

    private static TextBlock Para(string text) =>
        new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 14) };

    private void ShowTiles(bool force)
    {
        if (!force && ReferenceEquals(shownFiles, library.Files))
        {
            foreach (var child in tiles.Children.OfType<Border>()) Highlight(child);
            return;
        }
        shownFiles = library.Files;
        tiles.Children.Clear();
        foreach (var file in library.Files) tiles.Children.Add(Tile(file));
        UpdateSelectionButtons();
    }

    private Border Tile(LibraryFile file)
    {
        var thumb = new Image { Stretch = Stretch.Uniform, Width = 150, Height = 150 };
        var placeholder = new TextBlock
        {
            Text = file.Kind == MediaKind.Pdf ? "PDF" : "Photo", Foreground = Form.MutedBrush, FontSize = 16,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        var picture = new Grid { Height = 150, Background = (Brush)Application.Current.FindResource("Canvas") };
        picture.Children.Add(placeholder);
        picture.Children.Add(thumb);
        _ = LoadThumbAsync(thumb, placeholder, file);

        var from = file.From switch { "android" => "From the phone", "windows" => "From a PC", _ => "" };
        var when = file.Created?.LocalDateTime.ToString("d MMM yyyy") ?? "";
        var panel = new StackPanel();
        panel.Children.Add(picture);
        panel.Children.Add(new TextBlock
        {
            Text = file.Name, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 6, 0, 0), ToolTip = file.Name,
        });
        panel.Children.Add(new TextBlock
        {
            Text = string.Join(" · ", new[] { from, when, SizeText(file.Size) }.Where(s => s.Length > 0)),
            Foreground = Form.MutedBrush, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis,
        });

        var tile = new Border
        {
            Width = 176, Padding = new Thickness(12), Margin = new Thickness(0, 0, 12, 12), CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(2), Child = panel, Tag = file.Id, Cursor = Cursors.Hand, Background = Brushes.White,
        };
        Highlight(tile);
        tile.MouseLeftButtonUp += (_, _) =>
        {
            if (!selected.Remove(file.Id)) selected.Add(file.Id);
            Highlight(tile);
            UpdateSelectionButtons();
        };
        tile.MouseLeftButtonDown += async (_, e) =>
        {
            if (e.ClickCount != 2) return;
            e.Handled = true;
            await AddToJobAsync([file]);
        };
        return tile;
    }

    private void Highlight(Border tile)
    {
        var on = tile.Tag is string id && selected.Contains(id);
        tile.BorderBrush = (Brush)Application.Current.FindResource(on ? "Accent" : "Line");
        tile.Background = on ? (Brush)Application.Current.FindResource("AccentSoft") : Brushes.White;
    }

    private static string SizeText(long? bytes) => bytes switch
    {
        null => "",
        < 1024 * 1024 => $"{Math.Max(1, bytes.Value / 1024)} KB",
        _ => $"{bytes.Value / (1024.0 * 1024):0.#} MB",
    };

    private async Task LoadThumbAsync(Image target, TextBlock placeholder, LibraryFile file)
    {
        var bytes = await library.ThumbnailAsync(file);
        if (bytes == null) return;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 300;
            bmp.StreamSource = new MemoryStream(bytes);
            bmp.EndInit();
            bmp.Freeze();
            target.Source = bmp;
            placeholder.Visibility = Visibility.Collapsed;
        }
        catch (Exception)
        {
            // Keep the placeholder.
        }
    }

    private async Task AddSelectedToJobAsync() =>
        await AddToJobAsync(library.Files.Where(f => selected.Contains(f.Id)).ToList());

    private async Task AddToJobAsync(IReadOnlyList<LibraryFile> files)
    {
        if (files.Count == 0) return;
        addToJob.IsEnabled = false;
        status.Text = $"Downloading {files.Count} original(s)…";
        var problems = await state.AddFromLibraryAsync(files);
        selected.Clear();
        Refresh();
        if (problems.Count > 0)
        {
            MessageBox.Show(Owner, "These couldn't be added:\n\n" + string.Join("\n", problems.Take(15)),
                "PrintPrep", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        state.Navigate(Screen.Media);
    }

    private async Task RemoveSelectedAsync()
    {
        var files = library.Files.Where(f => selected.Contains(f.Id)).ToList();
        if (files.Count == 0) return;
        var what = files.Count == 1 ? $"“{files[0].Name}”" : $"these {files.Count} files";
        if (MessageBox.Show(Owner,
                $"Remove {what} from the shared library, on the phone and on this PC?\n\nThey go to your Google Drive trash, where they can be restored for 30 days.",
                "Remove from library", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
        {
            return;
        }
        selected.Clear();
        await library.TrashAsync(files);
    }

    private async Task PickAndUploadAsync()
    {
        var images = string.Join(";", MediaTypes.ImageExtensions.Select(e => "*" + e));
        var dialog = new OpenFileDialog
        {
            Title = "Upload photos and PDFs to the shared library",
            Multiselect = true,
            Filter = $"Photos and PDFs|{images};*.pdf|Photos|{images}|PDF documents|*.pdf",
        };
        if (dialog.ShowDialog(Owner) == true) await UploadAsync(dialog.FileNames);
    }

    private async Task UploadAsync(IEnumerable<string> paths)
    {
        var files = paths.SelectMany(p => Directory.Exists(p) ? Directory.EnumerateFiles(p) : new[] { p })
            .Where(p => MediaTypes.KindOf(p) != null).ToList();
        if (files.Count == 0) return;
        var problems = await library.UploadAsync(files, skipDuplicates: false);
        if (problems.Count > 0)
        {
            MessageBox.Show(Owner, "These couldn't be uploaded:\n\n" + string.Join("\n", problems.Take(15)),
                "PrintPrep", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private async Task SignOutAsync()
    {
        if (MessageBox.Show(Owner,
                "Sign out of the shared library on this PC? The files stay in your Google Drive and on the phone.",
                "Sign out", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
        {
            await library.SignOutAsync();
        }
    }
}
