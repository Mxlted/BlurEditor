using System.Globalization;

namespace BlurEditor.Editing;

public static class MaskColor
{
    public static string Format(uint color) => $"#{color & 0xFFFFFF:X6}";

    public static bool TryParse(string? text, out uint color)
    {
        color = 0;
        var hex = (text ?? string.Empty).Trim();
        if (hex.StartsWith('#')) hex = hex[1..];
        if (hex.Length == 3) hex = string.Concat(hex.SelectMany(c => new[] { c, c }));
        return hex.Length == 6 && uint.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out color);
    }
}
