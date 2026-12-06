using System.Windows;
using System.Windows.Threading;
using PrintPrep.Core.Storage;

namespace PrintPrep.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;

        // Phase 1 reads media from where it is on this PC. Phase 2 swaps in a shared store here.
        var state = new AppState(new LocalFileStore());
        var window = new MainWindow(state);
        MainWindow = window;
        window.Show();

        // Files passed on the command line (e.g. "Open with PrintPrep") go straight into the job.
        if (e.Args.Length > 0) _ = state.AddFilesAsync(e.Args);
    }

    private static void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show($"Something went wrong: {e.Exception.Message}", "PrintPrep", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }
}
