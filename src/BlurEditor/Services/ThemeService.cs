using System.Windows;
using BlurEditor.Models;
using Microsoft.Win32;

namespace BlurEditor.Services;

public static class ThemeService
{
    private static AppTheme _preference = AppTheme.System;
    private static bool _listening;

    public static bool IsDark(AppTheme preference)
    {
        if (preference == AppTheme.Dark) return true;
        if (preference == AppTheme.Light) return false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            // A missing value is Windows' default, which is light; only an unreadable registry falls back to dark.
            return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
        }
        catch { return true; }
    }

    /// <summary>Raised on the UI thread after <see cref="Apply"/> swapped the palette (windows re-apply their title-bar chrome).</summary>
    public static event Action? Changed;

    /// <summary>Whether the palette currently applied is the dark one.</summary>
    public static bool CurrentIsDark { get; private set; } = true;

    public static void Apply(AppTheme preference)
    {
        if (Application.Current is null) return;
        _preference = preference;
        if (preference == AppTheme.System) FollowSystemTheme();
        var dark = IsDark(preference);
        if (CurrentIsDark != dark)
        {
            var palette = dark ? "Dark" : "Light";
            Application.Current.Resources.MergedDictionaries[0] = new ResourceDictionary
            {
                Source = new Uri($"/BlurEditor;component/Themes/{palette}.xaml", UriKind.Relative)
            };
            CurrentIsDark = dark;
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// Subscribes once to the OS light/dark switch and re-applies while the preference is <see cref="AppTheme.System"/>;
    /// an explicit Dark/Light preference ignores the notification.
    /// </summary>
    private static void FollowSystemTheme()
    {
        if (_listening) return;
        _listening = true;
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is not (UserPreferenceCategory.General or UserPreferenceCategory.Color)) return;
            Application.Current?.Dispatcher.InvokeAsync(() =>
            {
                if (_preference == AppTheme.System && IsDark(AppTheme.System) != CurrentIsDark) Apply(AppTheme.System);
            });
        };
    }
}
