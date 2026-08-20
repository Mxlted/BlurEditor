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
        Set("AppBackgroundBrush", dark ? "#0E1117" : "#F4F6F9");
        Set("SurfaceBrush", dark ? "#161B24" : "#FFFFFF");
        Set("SurfaceRaisedBrush", dark ? "#1D2430" : "#F0F3F8");
        Set("SurfaceHoverBrush", dark ? "#273142" : "#E2E8F2");
        Set("ControlPressedBrush", dark ? "#334057" : "#D7DFEC");
        Set("BorderBrush", dark ? "#303A4B" : "#CDD5E1");
        Set("TextBrush", dark ? "#F3F6FA" : "#172033");
        Set("MutedTextBrush", dark ? "#98A4B7" : "#617087");
        Set("DisabledTextBrush", dark ? "#5F6A7A" : "#99A3B0");
        Set("AccentPressedBrush", dark ? "#5878E8" : "#4E6EDB");
        Set("AccentSoftBrush", dark ? "#33486FBA" : "#2A5574D8");
        Set("SliderTrackBrush", dark ? "#364153" : "#C7D0DE");
        Set("ScrollThumbBrush", dark ? "#647187" : "#95A2B5");
    }

    private static void Set(string key, string color) =>
        Application.Current.Resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
}
