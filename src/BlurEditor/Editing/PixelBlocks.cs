namespace BlurEditor.Editing;

/// <summary>Averages the blocks of a pixelated mask for the stage, the way FFmpeg's area scaling does it for the export.</summary>
public static class PixelBlocks
{
    /// <summary>
    /// Shrinks a picture to one pixel per block. The result replaces the beginning of <paramref name="pixels"/>: a block's place there
    /// never comes after its own points, so nothing is overwritten before it has been read.
    /// </summary>
    /// <param name="pixels">Four bytes per pixel, row by row, with <paramref name="perBlock"/> × <paramref name="perBlock"/> points for each block.</param>
    public static void Average(Span<byte> pixels, int columns, int rows, int perBlock)
    {
        var stride = columns * perBlock * 4;
        var count = perBlock * perBlock;
        for (var row = 0; row < rows; row++)
        for (var column = 0; column < columns; column++)
        {
            int first = count / 2, second = first, third = first, fourth = first;   // rounds to the nearest value
            for (var line = 0; line < perBlock; line++)
            {
                var points = pixels.Slice((row * perBlock + line) * stride + column * perBlock * 4, perBlock * 4);
                for (var at = 0; at + 3 < points.Length; at += 4)
                {
                    first += points[at];
                    second += points[at + 1];
                    third += points[at + 2];
                    fourth += points[at + 3];
                }
            }
            var block = pixels.Slice((row * columns + column) * 4, 4);
            block[0] = (byte)(first / count);
            block[1] = (byte)(second / count);
            block[2] = (byte)(third / count);
            block[3] = (byte)(fourth / count);
        }
    }
}
