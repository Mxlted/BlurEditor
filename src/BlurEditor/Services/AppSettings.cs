using BlurEditor.Models;

namespace BlurEditor.Services;

public sealed class AppSettings
{
    public const int MaxRecentFiles = 8;

    public BlurStrength DefaultBlurStrength { get; set; } = BlurStrength.High;
    public ExportQuality ExportQuality { get; set; } = ExportQuality.High;
    public bool RemoveAudioOnExport { get; set; }
    public bool OmitSourceMetadata { get; set; } = true;
    public AppTheme Theme { get; set; } = AppTheme.System;
    public bool AutomaticallyShowOutputFolder { get; set; }
    public bool RememberFolders { get; set; } = true;
    public string? LastOpenDirectory { get; set; }
    public string? LastExportDirectory { get; set; }
    public List<string> RecentFiles { get; set; } = new();
    public string? FfmpegOverride { get; set; }
    public bool ShowFfmpegCommand { get; set; }
    public double WindowWidth { get; set; } = 1280;
    public double WindowHeight { get; set; } = 820;
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public bool WindowMaximized { get; set; }
}
