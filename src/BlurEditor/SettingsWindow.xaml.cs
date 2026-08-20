using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using BlurEditor.Models;
using BlurEditor.Services;
using Microsoft.Win32;

namespace BlurEditor;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;

    public SettingsWindow(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;
        SelectTag(DefaultStrengthCombo, settings.DefaultBlurStrength.ToString());
        SelectTag(QualityCombo, settings.ExportQuality.ToString());
        SelectTag(ThemeCombo, settings.Theme.ToString());
        RememberFoldersCheck.IsChecked = settings.RememberFolders;
        AutoFolderCheck.IsChecked = settings.AutomaticallyShowOutputFolder;
        FfmpegPathText.Text = settings.FfmpegOverride ?? string.Empty;
        ShowCommandCheck.IsChecked = settings.ShowFfmpegCommand;
        SourceInitialized += (_, _) => WindowChromeService.Apply(this, ThemeService.IsDark(settings.Theme));
    }

    private void BrowseFfmpeg_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Select the folder containing ffmpeg.exe and ffprobe.exe" };
        if (Directory.Exists(FfmpegPathText.Text)) dialog.InitialDirectory = FfmpegPathText.Text;
        if (dialog.ShowDialog(this) == true) FfmpegPathText.Text = dialog.FolderName;
    }

    private void OpenLogs_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppLogger.LogDirectory);
        Process.Start(new ProcessStartInfo(AppLogger.LogDirectory) { UseShellExecute = true });
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        _settings.DefaultBlurStrength = ParseTag<BlurStrength>(DefaultStrengthCombo);
        _settings.ExportQuality = ParseTag<ExportQuality>(QualityCombo);
        _settings.Theme = ParseTag<AppTheme>(ThemeCombo);
        _settings.RememberFolders = RememberFoldersCheck.IsChecked == true;
        _settings.AutomaticallyShowOutputFolder = AutoFolderCheck.IsChecked == true;
        _settings.FfmpegOverride = string.IsNullOrWhiteSpace(FfmpegPathText.Text) ? null : FfmpegPathText.Text.Trim();
        _settings.ShowFfmpegCommand = ShowCommandCheck.IsChecked == true;
        SettingsService.Save(_settings);
        DialogResult = true;
    }

    private static void SelectTag(ComboBox comboBox, string value)
    {
        comboBox.SelectedItem = comboBox.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(item => string.Equals(item.Tag?.ToString(), value, StringComparison.OrdinalIgnoreCase));
    }

    private static T ParseTag<T>(ComboBox comboBox) where T : struct =>
        Enum.TryParse<T>((comboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString(), out var value) ? value : default;
}
