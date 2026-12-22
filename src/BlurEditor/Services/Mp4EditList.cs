using System.Buffers.Binary;
using System.Text;

namespace BlurEditor.Services;

/// <summary>
/// The edit list of one MP4/MOV track, which says when its first picture is shown. Almost every file with B-frames has one,
/// and so do losslessly trimmed files. FFmpeg (the export) follows it; Windows' player (the preview) does not, so without a
/// correction the two disagree about which frame belongs to a given time.
/// </summary>
/// <param name="EmptyTime">Time before the track starts (an initial empty edit).</param>
/// <param name="MediaStart">Position inside the track's own media where playback starts.</param>
/// <param name="EditCount">Number of non-empty edits; more than one means parts of the media are skipped or repeated.</param>
public readonly record struct Mp4EditList(TimeSpan EmptyTime, TimeSpan MediaStart, int EditCount)
{
    private const int MaximumEntries = 1024;

    /// <summary>
    /// What to add to FFmpeg's time to see the same frame in Windows' player, measured with numbered frames: the player counts
    /// from the start of the media, except after an empty edit, where it shows the first picture at zero.
    /// </summary>
    public TimeSpan PlayerOffset => EmptyTime > TimeSpan.Zero ? -EmptyTime : MediaStart;

    private readonly record struct Box(string Type, long Start, long End);

    /// <summary>Reads the edit list of the track with this ID; <c>null</c> when the file has no such track or no edit list.</summary>
    public static Mp4EditList? Read(Stream file, uint trackId)
    {
        if (Find(file, 0, file.Length, "moov") is not { } movie || Find(file, movie, "mvhd") is not { } movieHeader) return null;
        var movieScale = ReadFieldAfterDates(file, movieHeader);
        foreach (var track in Boxes(file, movie.Start, movie.End).Where(box => box.Type == "trak"))
        {
            if (Find(file, track, "tkhd") is not { } header || ReadFieldAfterDates(file, header) != trackId) continue;
            if (Find(file, track, "edts") is not { } edits || Find(file, edits, "elst") is not { } list ||
                Find(file, track, "mdia") is not { } media || Find(file, media, "mdhd") is not { } mediaHeader) return null;
            var mediaScale = ReadFieldAfterDates(file, mediaHeader);
            return movieScale == 0 || mediaScale == 0 ? null : ReadEntries(file, list, movieScale, mediaScale);
        }
        return null;
    }

    private static Mp4EditList? ReadEntries(Stream file, Box list, uint movieScale, uint mediaScale)
    {
        var header = ReadAt(file, list.Start, 8);
        var wide = header[0] == 1;
        var size = wide ? 20 : 12;
        var count = (int)Math.Min(BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(4)), MaximumEntries);
        var data = ReadAt(file, list.Start + 8, count * size);
        var empty = TimeSpan.Zero;
        var mediaStart = TimeSpan.Zero;
        var edits = 0;
        for (var index = 0; index < count; index++)
        {
            var entry = data.AsSpan(index * size, size);
            var duration = wide ? (long)BinaryPrimitives.ReadUInt64BigEndian(entry) : BinaryPrimitives.ReadUInt32BigEndian(entry);
            var mediaTime = wide ? BinaryPrimitives.ReadInt64BigEndian(entry[8..]) : BinaryPrimitives.ReadInt32BigEndian(entry[4..]);
            if (mediaTime < 0)
            {
                if (index == 0) empty = TimeSpan.FromSeconds((double)duration / movieScale);
                continue;
            }
            if (edits++ == 0) mediaStart = TimeSpan.FromSeconds((double)mediaTime / mediaScale);
        }
        return edits == 0 ? null : new Mp4EditList(empty, mediaStart, edits);
    }

    /// <summary>mvhd and mdhd carry their time scale, and tkhd its track ID, right after two dates whose width depends on the version.</summary>
    private static uint ReadFieldAfterDates(Stream file, Box box)
    {
        var data = ReadAt(file, box.Start, 24);
        return BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(data[0] == 1 ? 20 : 12));
    }

    private static Box? Find(Stream file, Box parent, string type) => Find(file, parent.Start, parent.End, type);
    private static Box? Find(Stream file, long start, long end, string type)
    {
        foreach (var box in Boxes(file, start, end)) if (box.Type == type) return box;
        return null;
    }

    private static IEnumerable<Box> Boxes(Stream file, long start, long end)
    {
        for (var position = start; position + 8 <= end;)
        {
            var header = ReadAt(file, position, 8);
            long size = BinaryPrimitives.ReadUInt32BigEndian(header);
            var headerSize = 8;
            if (size == 1)
            {
                size = (long)BinaryPrimitives.ReadUInt64BigEndian(ReadAt(file, position + 8, 8));
                headerSize = 16;
            }
            else if (size == 0) size = end - position;   // "extends to the end of the file"
            if (size < headerSize || size > end - position) yield break;
            yield return new Box(Encoding.Latin1.GetString(header, 4, 4), position + headerSize, position + size);
            position += size;
        }
    }

    private static byte[] ReadAt(Stream file, long position, int count)
    {
        var data = new byte[count];
        file.Position = position;
        file.ReadExactly(data);
        return data;
    }
}
