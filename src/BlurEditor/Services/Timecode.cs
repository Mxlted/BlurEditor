using System.Globalization;

namespace BlurEditor.Services;

public static class Timecode
{
    public static string Format(TimeSpan value)
    {
        value = value < TimeSpan.Zero ? TimeSpan.Zero : value;
        var totalHours = (long)value.TotalHours;
        return $"{totalHours:00}:{value.Minutes:00}:{value.Seconds:00}.{value.Milliseconds:000}";
    }

    public static bool TryParse(string? text, out TimeSpan value)
    {
        // A bare number means seconds. This has to be tried first: TimeSpan.TryParse("5") reads it as 5 *days*,
        // which would silently clamp the field to the end of the video instead of moving it to 5 s.
        var trimmed = text?.Trim();
        if (!string.IsNullOrEmpty(trimmed) && !trimmed.Contains(':') &&
            double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && seconds >= 0)
        {
            value = TimeSpan.FromSeconds(seconds);
            return true;
        }
        if (TimeSpan.TryParse(text, CultureInfo.InvariantCulture, out value) && value >= TimeSpan.Zero) return true;
        value = default;
        return false;
    }
}
