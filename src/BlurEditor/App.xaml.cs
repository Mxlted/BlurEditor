using System.Windows;

namespace BlurEditor;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            Services.AppLogger.Error("Unhandled UI error", args.Exception);
            MessageBox.Show(
                "BlurEditor encountered an unexpected error. Details were written to the local log.",
                "BlurEditor", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        var settings = Services.SettingsService.Load();
        Services.ThemeService.Apply(settings.Theme);
        var window = new MainWindow(settings, e.Args.FirstOrDefault());
        MainWindow = window;
        window.Show();
    }
}
