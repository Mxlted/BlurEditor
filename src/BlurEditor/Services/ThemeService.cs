using System.Windows;
using System.Windows.Media;
using BlurEditor.Models;
using Microsoft.Win32;

namespace BlurEditor.Services;

public static class ThemeService
{
    public static bool IsDark(AppTheme preference)
    {
        if (preference == AppTheme.Dark) return true;
        if (preference == AppTheme.Light) return false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return !Equals(key?.GetValue("AppsUseLightTheme"), 1);
        }
        catch { return true; }
    }

    public static void Apply(AppTheme preference)
    {
        if (Application.Current is null) return;
        var dark = IsDark(preference);
        Set("AppBackgroundBrush", dark ? "#121212" : "#F4F6F9");
        Set("SurfaceBrush", dark ? "#1A1A1A" : "#FFFFFF");
        Set("SurfaceRaisedBrush", dark ? "#232323" : "#F0F3F8");
        Set("SurfaceHoverBrush", dark ? "#2C2C2C" : "#E2E8F2");
        Set("ControlPressedBrush", dark ? "#383838" : "#D7DFEC");
        Set("BorderBrush", dark ? "#353535" : "#CDD5E1");
        Set("TextBrush", dark ? "#F2F2F2" : "#172033");
        Set("MutedTextBrush", dark ? "#A0A0A0" : "#617087");
        Set("DisabledTextBrush", dark ? "#6B6B6B" : "#99A3B0");
        Set("AccentPressedBrush", dark ? "#5878E8" : "#4E6EDB");
        Set("AccentSoftBrush", dark ? "#335C7FD0" : "#2A5574D8");
        Set("SliderTrackBrush", dark ? "#3A3A3A" : "#C7D0DE");
        Set("ScrollThumbBrush", dark ? "#707070" : "#95A2B5");
    }

    private static void Set(string key, string color) =>
        Application.Current.Resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
}
