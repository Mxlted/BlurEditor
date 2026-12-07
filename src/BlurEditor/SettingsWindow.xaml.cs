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
        OmitMetadataCheck.IsChecked = settings.OmitSourceMetadata;
        FfmpegPathText.Text = settings.FfmpegOverride ?? string.Empty;
        ShowCommandCheck.IsChecked = settings.ShowFfmpegCommand;
        // Chrome follows the palette that is live right now (a system-theme switch can land while the dialog is open).
        SourceInitialized += (_, _) => ApplyWindowChrome();
        ContentRendered += (_, _) => ApplyWindowChrome();   // caption colours only stick once the window is composed
        ThemeService.Changed += ApplyWindowChrome;
        Closed += (_, _) => ThemeService.Changed -= ApplyWindowChrome;
    }

    private void ApplyWindowChrome() => WindowChromeService.Apply(this, ThemeService.CurrentIsDark);

    internal void FocusMediaTools()
    {
        FfmpegPathText.BringIntoView();
        FfmpegPathText.Focus();
        FfmpegPathText.SelectAll();
    }

    private void BrowseFfmpeg_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Select the folder containing ffmpeg.exe and ffprobe.exe" };
        if (Directory.Exists(FfmpegPathText.Text)) dialog.InitialDirectory = FfmpegPathText.Text;
        if (dialog.ShowDialog(this) == true) FfmpegPathText.Text = dialog.FolderName;
    }

    private void FfmpegPathText_TextChanged(object sender, TextChangedEventArgs e) => FfmpegValidationText.Visibility = Visibility.Collapsed;

    private void OpenLogs_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppLogger.LogDirectory);
        Process.Start(new ProcessStartInfo(AppLogger.LogDirectory) { UseShellExecute = true });
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var ffmpegOverride = string.IsNullOrWhiteSpace(FfmpegPathText.Text) ? null : FfmpegPathText.Text.Trim();
        if (ffmpegOverride is not null && ValidateFfmpegFolder(ffmpegOverride) is { } problem)
        {
            FfmpegValidationText.Text = problem;
            FfmpegValidationText.Visibility = Visibility.Visible;
            FfmpegPathText.Focus();
            return;
        }

        _settings.DefaultBlurStrength = ParseTag<BlurStrength>(DefaultStrengthCombo);
        _settings.ExportQuality = ParseTag<ExportQuality>(QualityCombo);
        _settings.Theme = ParseTag<AppTheme>(ThemeCombo);
        _settings.RememberFolders = RememberFoldersCheck.IsChecked == true;
        _settings.AutomaticallyShowOutputFolder = AutoFolderCheck.IsChecked == true;
        _settings.OmitSourceMetadata = OmitMetadataCheck.IsChecked == true;
        _settings.FfmpegOverride = ffmpegOverride;
        _settings.ShowFfmpegCommand = ShowCommandCheck.IsChecked == true;
        SettingsService.Save(_settings);
        DialogResult = true;
    }

    /// <summary>The override must be a folder holding both executables; anything else is reported inline instead of failing at the next open.</summary>
    private static string? ValidateFfmpegFolder(string folder)
    {
        if (!Directory.Exists(folder)) return "That folder does not exist. Leave the field empty to use the bundled FFmpeg or the one on PATH.";
        var missing = new[] { "ffmpeg.exe", "ffprobe.exe" }.Where(name => !File.Exists(Path.Combine(folder, name))).ToArray();
        return missing.Length == 0 ? null : $"{string.Join(" and ", missing)} not found in that folder.";
    }

    private static void SelectTag(ComboBox comboBox, string value)
    {
        comboBox.SelectedItem = comboBox.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(item => string.Equals(item.Tag?.ToString(), value, StringComparison.OrdinalIgnoreCase));
    }

    private static T ParseTag<T>(ComboBox comboBox) where T : struct =>
        Enum.TryParse<T>((comboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString(), out var value) ? value : default;
}
