using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace BlurEditor.Services;

public static class WindowChromeService
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaUseImmersiveDarkModeLegacy = 19;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaBorderColor = 34;
    private const int DwmwaCaptionColor = 35;
    private const int DwmwaTextColor = 36;

    private static readonly TimeSpan RefreshDelay = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Keeps the title bar in the app's colours for as long as the window is open; call it from the constructor.
    /// Windows ignores the caption colour until the window has been composed, and drops it again, without sending any message,
    /// after some redraws (a video starts, a panel appears for the first time). Nothing tells when that happened, so the colours
    /// are set again shortly after every layout change, which costs a few microseconds.
    /// </summary>
    public static void Attach(Window window)
    {
        var changedAgain = false;
        var refresh = new DispatcherTimer { Interval = RefreshDelay };
        refresh.Tick += (_, _) =>
        {
            Refresh();
            if (!changedAgain) refresh.Stop();
            changedAgain = false;
        };

        window.SourceInitialized += (_, _) => Refresh();   // the dark flag, before the first paint: no light caption flash
        window.ContentRendered += (_, _) => Refresh();
        window.LayoutUpdated += OnLayoutUpdated;
        ThemeService.Changed += Refresh;
        window.Closed += (_, _) =>
        {
            ThemeService.Changed -= Refresh;
            window.LayoutUpdated -= OnLayoutUpdated;
            refresh.Stop();
        };

        void Refresh() => Apply(window, ThemeService.CurrentIsDark);

        void OnLayoutUpdated(object? sender, EventArgs e)
        {
            if (refresh.IsEnabled) changedAgain = true;   // the last change always gets the full delay
            else refresh.Start();
        }
    }

    private static void Apply(Window window, bool dark)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        var darkValue = dark ? 1 : 0;
        var rounded = 2;
        var captionColor = ColorRef(window, "SurfaceBrush");
        var borderColor = ColorRef(window, "BorderBrush");
        var textColor = ColorRef(window, "TextBrush");
        _ = DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkMode, ref darkValue, sizeof(int));
        _ = DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkModeLegacy, ref darkValue, sizeof(int));
        _ = DwmSetWindowAttribute(handle, DwmwaWindowCornerPreference, ref rounded, sizeof(int));
        _ = DwmSetWindowAttribute(handle, DwmwaBorderColor, ref borderColor, sizeof(int));
        _ = DwmSetWindowAttribute(handle, DwmwaCaptionColor, ref captionColor, sizeof(int));
        _ = DwmSetWindowAttribute(handle, DwmwaTextColor, ref textColor, sizeof(int));
    }

    private static int ColorRef(Window window, string key)
    {
        var color = ((SolidColorBrush)window.FindResource(key)).Color;
        return color.R | color.G << 8 | color.B << 16;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
