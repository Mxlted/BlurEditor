using System.Windows;
using BlurEditor.Services;

namespace BlurEditor;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            AppLogger.Error("Unhandled UI error", args.Exception);
            args.Handled = true;
            // Non-fatal UI faults surface inline; a modal box for every render hiccup is worse than the hiccup.
            if (MainWindow is MainWindow main && main.IsLoaded)
            {
                main.ReportNonFatalError(args.Exception);
                return;
            }
            MessageBox.Show(
                "BlurEditor encountered an unexpected error. Details were written to the local log.",
                "BlurEditor", MessageBoxButton.OK, MessageBoxImage.Error);
            // Before the main window exists there is nothing to recover into; a half-constructed app must not linger.
            Shutdown(1);
        };
        // Faulted fire-and-forget tasks (e.g. the open watchdog) are logged rather than crashing the finalizer thread.
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppLogger.Error("Unobserved task error", args.Exception);
            args.SetObserved();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            AppLogger.Error($"Unhandled error (terminating={args.IsTerminating})", args.ExceptionObject as Exception);

        var settings = SettingsService.Load();
        ThemeService.Apply(settings.Theme);
        var window = new MainWindow(settings, e.Args.FirstOrDefault());
        MainWindow = window;
        window.Show();
    }
}
