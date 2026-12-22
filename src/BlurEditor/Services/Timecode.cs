using System.Globalization;

namespace BlurEditor.Services;

public static class Timecode
{
    /// <summary>Longest value <see cref="TryParse"/> accepts; anything beyond is a typo, not a timecode.</summary>
    public static readonly TimeSpan Maximum = TimeSpan.FromHours(1000);

    public static string Format(TimeSpan value)
    {
        value = value < TimeSpan.Zero ? TimeSpan.Zero : value;
        var totalHours = (long)value.TotalHours;
        return $"{totalHours:00}:{value.Minutes:00}:{value.Seconds:00}.{value.Milliseconds:000}";
    }

    /// <summary>A rough length for people: "0:42", "12:05" or "1:02:05". Rounds up, so that it never says nothing is left.</summary>
    public static string FormatShort(TimeSpan value)
    {
        value = TimeSpan.FromSeconds(Math.Ceiling(Math.Max(0, value.TotalSeconds)));
        return value.TotalHours >= 1 ? $"{(long)value.TotalHours}:{value.Minutes:00}:{value.Seconds:00}" : $"{value.Minutes}:{value.Seconds:00}";
    }

    /// <summary>
    /// Accepts bare seconds ("5", "3.25", "1e3"), minutes:seconds ("1:30" is 90 s — <see cref="TimeSpan"/> itself would
    /// read it as 1 h 30 min, and a bare "5" as 5 days) and full hh:mm:ss[.fff]. Never throws: non-finite, negative
    /// and absurd values are rejected.
    /// </summary>
    public static bool TryParse(string? text, out TimeSpan value)
    {
        value = default;
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return false;
        var parts = trimmed.Split(':');
        switch (parts.Length)
        {
            case 1:
                return TrySeconds(parts[0], out value);
            case 2:
                if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) ||
                    !TrySeconds(parts[1], out var seconds) || seconds >= TimeSpan.FromMinutes(1)) return false;
                value = TimeSpan.FromMinutes(minutes) + seconds;
                return value <= Maximum;
            default:
                if (TimeSpan.TryParse(trimmed, CultureInfo.InvariantCulture, out value) && value >= TimeSpan.Zero && value <= Maximum) return true;
                value = default;
                return false;
        }
    }

    private static bool TrySeconds(string text, out TimeSpan value)
    {
        value = default;
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) ||
            !double.IsFinite(seconds) || seconds < 0 || seconds > Maximum.TotalSeconds) return false;
        value = TimeSpan.FromSeconds(seconds);
        return true;
    }
}
