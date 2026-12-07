using BlurEditor.Models;

namespace BlurEditor.Editing;

public readonly record struct DisplayPoint(double X, double Y);
public readonly record struct DisplayRect(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public bool Contains(DisplayPoint point) => point.X >= X && point.X <= Right && point.Y >= Y && point.Y <= Bottom;
}

public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
}

public static class VideoCoordinateMapper
{
    public static DisplayRect CalculateViewport(double containerWidth, double containerHeight, double displayAspectRatio)
    {
        if (containerWidth <= 0 || containerHeight <= 0 || displayAspectRatio <= 0)
            return new DisplayRect(0, 0, 0, 0);

        var containerAspect = containerWidth / containerHeight;
        if (containerAspect > displayAspectRatio)
        {
            var height = containerHeight;
            var width = height * displayAspectRatio;
            return new DisplayRect((containerWidth - width) / 2, 0, width, height);
        }

        var fittedWidth = containerWidth;
        var fittedHeight = fittedWidth / displayAspectRatio;
        return new DisplayRect(0, (containerHeight - fittedHeight) / 2, fittedWidth, fittedHeight);
    }

    public static bool TryDisplayToNormalized(DisplayPoint point, DisplayRect viewport, out DisplayPoint normalized)
    {
        normalized = default;
        if (viewport.Width <= 0 || viewport.Height <= 0 || !viewport.Contains(point)) return false;
        normalized = new DisplayPoint(
            Math.Clamp((point.X - viewport.X) / viewport.Width, 0, 1),
            Math.Clamp((point.Y - viewport.Y) / viewport.Height, 0, 1));
        return true;
    }

    public static DisplayRect NormalizedToDisplay(NormalizedRect rect, DisplayRect viewport) => new(
        viewport.X + rect.X * viewport.Width,
        viewport.Y + rect.Y * viewport.Height,
        rect.Width * viewport.Width,
        rect.Height * viewport.Height);

    /// <summary>Maps a normalized rect onto an even-aligned pixel rect; an empty frame yields <c>default</c> instead of throwing.</summary>
    public static PixelRect NormalizedToPixels(NormalizedRect value, int frameWidth, int frameHeight)
    {
        if (frameWidth <= 0 || frameHeight <= 0) return default;
        var rect = value.Clamp();
        var left = Math.Clamp((int)Math.Floor(rect.X * frameWidth), 0, Math.Max(0, frameWidth - 1));
        var top = Math.Clamp((int)Math.Floor(rect.Y * frameHeight), 0, Math.Max(0, frameHeight - 1));
        const double boundaryEpsilon = 1e-9;
        var right = Math.Clamp((int)Math.Ceiling((rect.X + rect.Width) * frameWidth - boundaryEpsilon), left + 1, frameWidth);
        var bottom = Math.Clamp((int)Math.Ceiling((rect.Y + rect.Height) * frameHeight - boundaryEpsilon), top + 1, frameHeight);

        // Chroma-subsampled video and hardware encoders are happiest on even crop boundaries.
        left &= ~1;
        top &= ~1;
        right = Math.Min(frameWidth, (right + 1) & ~1);
        bottom = Math.Min(frameHeight, (bottom + 1) & ~1);
        if (right <= left) right = Math.Min(frameWidth, left + 2);
        if (bottom <= top) bottom = Math.Min(frameHeight, top + 2);
        return new PixelRect(left, top, right - left, bottom - top);
    }
}
