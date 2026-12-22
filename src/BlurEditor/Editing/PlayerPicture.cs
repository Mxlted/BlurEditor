using BlurEditor.Models;

namespace BlurEditor.Editing;

/// <summary>
/// How to get from the picture that Windows' player shows to the upright one that masks and the export mean. The player ignores
/// the note with which phones store upright recordings sideways. In 8-bit HEVC MP4s it also shows the filling that encoders add
/// to complete their last blocks: 1080p recordings become 1088 rows high, and everything in them seems to be a little higher up.
/// </summary>
/// <param name="Turn">Degrees by which to turn the player's picture clockwise.</param>
/// <param name="Width">Share of the player's picture, from its left edge, that is video. The rest is filling.</param>
/// <param name="Height">The same from its top edge.</param>
public readonly record struct PlayerPicture(int Turn, double Width, double Height)
{
    /// <summary>Encoders use blocks of up to 64 pixels. If more is hidden, something was cropped, and that can be on any side.</summary>
    private const int LargestBlock = 64;

    /// <summary>Converted copies are upright and have no filling.</summary>
    public static readonly PlayerPicture Upright = new(0, 1, 1);

    /// <returns><c>null</c> when the size that the player reports has no safe explanation: show a converted copy then.</returns>
    public static PlayerPicture? Find(VideoMetadata video, int reportedWidth, int reportedHeight)
    {
        if (reportedWidth <= 0 || reportedHeight <= 0 || video.HasMisleadingShape) return null;
        return Match(video.CodedWidth, video.CodedHeight) ?? Match(video.FilledWidth, video.FilledHeight);

        PlayerPicture? Match(int width, int height)
        {
            if (width - video.CodedWidth is < 0 or >= LargestBlock || height - video.CodedHeight is < 0 or >= LargestBlock) return null;
            // The player widens non-square pixels itself, except in AVI. Either way the picture is complete, and the stage gives it its shape.
            var fits = height == reportedHeight && (width == reportedWidth || Math.Abs(width * video.SampleAspectRatio - reportedWidth) <= 1);
            return fits ? new PlayerPicture(-video.RotationDegrees, (double)video.CodedWidth / width, (double)video.CodedHeight / height) : null;
        }
    }
}
