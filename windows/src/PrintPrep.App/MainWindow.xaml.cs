using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using PrintPrep.App.Updating;
using PrintPrep.App.Views;

namespace PrintPrep.App;

/// <summary>The shell: a navigation rail on the left and one of the screens on the right.</summary>
public partial class MainWindow : Window
{
    private readonly AppState state;
    private readonly Dictionary<Screen, FrameworkElement> screens;

    public MainWindow(AppState state)
    {
        this.state = state;
        InitializeComponent();
        screens = new Dictionary<Screen, FrameworkElement>
        {
            [Screen.Media] = new MediaView(state),
            [Screen.Prep] = new PrepView(state),
            [Screen.Preview] = new PreviewView(state),
            [Screen.Library] = new LibraryView(state),
            [Screen.Settings] = new SettingsView(state),
        };
        state.NavigateRequested += ShowScreen;
        state.ItemsChanged += UpdateSummary;
        state.SettingsChanged += UpdateSummary;
        UpdateSummary();
        ShowScreen(Screen.Media);

        // Read Canon's driver options and its current Printing Preferences once the window is up; and
        // again whenever the user comes back to PrintPrep (they may have changed them in Canon's dialog).
        Loaded += (_, _) =>
        {
            state.Driver.Load();
            state.Driver.PullFromPrinter();
            Updater.CleanUp();
            if (state.Prefs.CheckForUpdates) _ = UpdatePrompt.CheckAsync(state, this, quiet: true);
        };
        Activated += (_, _) => state.Driver.PullFromPrinter();
    }

    private void ShowScreen(Screen screen)
    {
        Host.Content = screens[screen];
        var index = (int)screen;
        if (Nav.SelectedIndex != index) Nav.SelectedIndex = index;
    }

    private void Nav_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Nav.SelectedItem is ListBoxItem { Tag: string tag } && Enum.TryParse<Screen>(tag, out var screen))
        {
            Host.Content = screens[screen];
        }
    }

    private void UpdateSummary()
    {
        var plan = state.Plan;
        JobSummary.Text = state.Items.Count == 0
            ? "No media yet."
            : $"{state.Items.Count} item(s)\n{plan.Sheets.Count} page(s) · {plan.PaperCount} sheet(s) of paper";
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        state.SavePrefs();
        base.OnClosing(e);
    }
}
